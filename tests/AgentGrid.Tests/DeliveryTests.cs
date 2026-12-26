// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks that nothing is lost or done twice when the network is bad, and that little is sent.</summary>
internal sealed class DeliveryTests
{
    /// <summary>The size of the file that is sent.</summary>
    private const int FileSize = 12 * 1024 * 1024;

    /// <summary>The bytes that go through before the connection breaks again.</summary>
    private const int Stretch = 3 * 1024 * 1024;

    /// <summary>The first and the second commit.</summary>
    private const string TwoCommits = "2";

    /// <summary>Longer than a silent peer is trusted.</summary>
    private static readonly TimeSpan _silence = TimeSpan.FromSeconds(40);

    /// <summary>An answer that is given while the host is away reaches it later.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task AnswerWaitsForTheHost()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint with { Port = node.Relay.Port });
        await master.ReadyAsync();
        var run = master.Start(FakeDriver.AskPrompt);
        await master.ReachAsync(run, RunPhase.AwaitingApproval);

        node.Relay.Cut();
        await Wait.UntilAsync(() => master.State.State == LinkState.Offline);
        master.Link.ResolveApproval(run, master.Observer.Approval, new(IsAllowed: true, []));
        node.Relay.Restore();
        await Wait.UntilAsync(() => master.State.State == LinkState.Online);
        _ = master.Link.AttachRun(run, 0);

        await master.ReachAsync(run, RunPhase.Completed);
        await Assert.That(master.Observer.GetText(run)).IsEqualTo("allowed");
    }

    /// <summary>A command whose answer was lost is asked again, but done once.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task CommandIsDoneOnce()
    {
        using var repository = await TestRepository.CreateAsync();
        var hook = Path.Combine(repository.Root, ".git", "hooks", "pre-commit");
        await File.WriteAllTextAsync(hook, "#!/bin/sh\necho started > .git/started\nsleep 2\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        repository.Write(TestRepository.FileName, "changed\n");
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint with { Port = node.Relay.Port });
        await master.ReadyAsync();
        var command = new ProjectCommand(ProjectAction.Commit, repository.Root) { Text = "Second", Paths = [TestRepository.FileName] };
        var answer = HostCalls.RunProjectAsync(master.Link, command, CancellationToken.None);
        await Wait.UntilAsync(() => File.Exists(Path.Combine(repository.Root, ".git", "started")));
        node.Relay.Cut();
        node.Relay.Restore();

        await Assert.That((await answer).Problem).IsEmpty();
        await Assert.That((await repository.GitAsync("rev-list", "--count", "HEAD")).Trim()).IsEqualTo(TwoCommits);
    }

    /// <summary>A file arrives complete although the connection breaks again and again.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task FileSurvivesABadConnection()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint with { Port = node.Relay.Port });
        await master.ReadyAsync();
        var content = RandomNumberGenerator.GetBytes(FileSize);
        var hash = Convert.ToHexStringLower(SHA256.HashData(content));

        await using var source = new MemoryStream(content);
        await BreakAsync(node.Relay, HostCalls.UploadAsync(master.Link, hash, source, CancellationToken.None));
        await using var target = new MemoryStream();
        await BreakAsync(node.Relay, HostCalls.DownloadAsync(master.Link, hash, target, CancellationToken.None));
        await Assert.That(target.ToArray().AsSpan().SequenceEqual(content)).IsTrue();
    }

    /// <summary>A connection that loses everything without closing is noticed and replaced.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task DeadConnectionIsReplaced()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint with { Port = node.Relay.Port });
        await master.ReadyAsync();
        node.Relay.Silence();
        await Wait.UntilAsync(() => master.State.State == LinkState.Offline, _silence);
        await Wait.UntilAsync(() => master.State.State == LinkState.Online);
    }

    /// <summary>The outcome of a task that ended while the master was away is still there after the host was restarted.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task ResultSurvivesARestart()
    {
        await using var grid = await TestGrid.StartAsync("North");
        var task = grid.Start("the answer", [0], []);
        await grid.Masters[0].ReachAsync(task, RunPhase.Completed);
        await grid.Nodes[0].RestartAsync();

        await using var master = new TestMaster(grid.Nodes[0].Endpoint);
        await Wait.UntilAsync(() => Array.Exists(master.Observer.Listed, item => item.RunId == task));
        _ = master.Link.AttachRun(task, 0);
        await master.ReachAsync(task, RunPhase.Completed);
        await Assert.That(master.Observer.GetText(task)).Contains("the answer");
    }

    /// <summary>Text takes much less room on the network than in memory.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task TextIsCompressed()
    {
        const int Lines = 2000;
        const int Saving = 2;
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint with { Port = node.Relay.Port });
        await master.ReadyAsync();
        var builder = new StringBuilder();
        for (var number = 0; number < Lines; number++)
        {
            _ = builder.Append(CultureInfo.InvariantCulture, $"src/Service{number}.cs({number}): the test reads the file and passes.\n");
        }

        var text = builder.ToString();
        var before = node.Relay.Bytes;
        var run = master.Start(text);
        await master.ReachAsync(run, RunPhase.Completed);
        await Assert.That(master.Observer.GetText(run)).IsEqualTo(text);
        await Assert.That(node.Relay.Bytes - before).IsLessThan(text.Length / Saving);
    }

    /// <summary>Breaks the connection several times while something is on its way.</summary>
    /// <param name="relay">The network.</param>
    /// <param name="transfer">The transfer.</param>
    /// <returns>A task that ends with the transfer.</returns>
    private static async Task BreakAsync(TcpRelay relay, Task transfer)
    {
        const int Breaks = 3;
        for (var count = 0; count < Breaks; count++)
        {
            var next = relay.Bytes + Stretch;
            await Wait.UntilAsync(() => relay.Bytes > next || transfer.IsCompleted);
            relay.Cut();
            relay.Restore();
        }

        await transfer;
    }
}
