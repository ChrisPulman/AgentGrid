// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;
using SkiaSharp;

namespace AgentGrid.Tests;

/// <summary>Runs the agents installed on this machine. These tests use the owner's accounts, so they only run on request.</summary>
[NotInParallel]
internal sealed class LiveAgentTests
{
    /// <summary>How long an agent may take.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromMinutes(4);

    /// <summary>How often to look for an approval.</summary>
    private static readonly TimeSpan _interval = TimeSpan.FromMilliseconds(100);

    /// <summary>Each installed agent answers, remembers the conversation and asks before it writes.</summary>
    /// <param name="kind">The agent.</param>
    /// <param name="model">The model.</param>
    /// <returns>The test.</returns>
    [Test]
    [Explicit]
    [Arguments(AgentKind.Claude, "haiku")]
    [Arguments(AgentKind.Codex, "")]
    internal async Task InstalledAgentWorks(AgentKind kind, string model)
    {
        using var folder = new TestFolder();
        using var workspace = new TestFolder();
        new NodeStore(folder.Path).SaveSettings(new() { Port = 0, DefaultFolder = workspace.Path });
        await using var host = NodeHost.TryStart(folder.Path)!;
        await using var master = new TestMaster(host.Endpoint);
        await master.ReadyAsync(kind, _patience);
        var agent = Array.Find(master.Catalog, agent => agent.Kind == kind && agent.IsUsable)!;
        var request = new RunRequest(
            Guid.NewGuid(),
            agent.Id,
            "Live",
            model,
            "low",
            PermissionLevel.Supervised,
            string.Empty,
            "End every answer with the word GRID.",
            "Remember the number 4817. Answer with OK only.",
            string.Empty,
            Guid.Empty,
            0);

        await FinishAsync(master, request);
        await Assert.That(master.Observer.GetText(request.RunId)).Contains("GRID");

        var followUp = request with
        {
            RunId = Guid.NewGuid(),
            SessionId = master.Observer.Session,
            Prompt = "Create the file number.txt in the current folder. It must contain only the number I gave you. Do it now.",
        };
        await FinishAsync(master, followUp);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(workspace.Path, "number.txt"))).Contains("4817");
        await Assert.That(master.Observer.Usage.OutputTokens).IsGreaterThan(0);
        await Assert.That(master.Observer.Approvals).IsGreaterThan(0);
    }

    /// <summary>Claude plans a task, Codex does a part of it, and Claude uses the result.</summary>
    /// <returns>The test.</returns>
    [Test]
    [Explicit]
    internal async Task InstalledAgentsShareATask()
    {
        using var folder = new TestFolder();
        using var repository = await TestRepository.CreateAsync();
        var settings = new NodeSettings { Port = 0 };
        new NodeStore(folder.Path).SaveSettings(settings);
        await using var host = NodeHost.TryStart(folder.Path)!;
        await using var master = new TestMaster(host.Endpoint);
        await master.ReadyAsync(AgentKind.Claude, _patience);
        await master.ReadyAsync(AgentKind.Codex, _patience);
        var request = new TaskRequest(
            Guid.NewGuid(),
            "Have the Codex node create the file word.txt that contains one random English word of its choice. Then tell me the word.",
            [CreateProfile(master, settings.Id, AgentKind.Claude, "haiku")],
            [CreateProfile(master, settings.Id, AgentKind.Codex, string.Empty)],
            string.Empty,
            string.Empty) { Project = new(Guid.NewGuid(), "Words", string.Empty, [new(settings.Id, repository.Root)]) };
        await RunTaskAsync(master, request);
        await Assert.That(master.Observer.GetLane(request.TaskId, 1)).IsNotNull();
        var word = repository.Read("word.txt");
        await Assert.That(master.Observer.GetText(request.TaskId)).Contains(word.Trim());
    }

    /// <summary>An installed agent sees a picture and publishes its skills and MCP servers.</summary>
    /// <param name="kind">The agent.</param>
    /// <param name="model">The model.</param>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [Explicit]
    [Arguments(AgentKind.Claude, "haiku")]
    [Arguments(AgentKind.Codex, "")]
    internal async Task InstalledAgentSeesAPicture(AgentKind kind, string model)
    {
        const int Side = 64;
        using var folder = new TestFolder();
        using var workspace = new TestFolder();
        var settings = new NodeSettings { Port = 0, DefaultFolder = workspace.Path };
        new NodeStore(folder.Path).SaveSettings(settings);
        await using var host = NodeHost.TryStart(folder.Path)!;
        await using var master = new TestMaster(host.Endpoint);
        await master.ReadyAsync(kind, _patience);
        using var bitmap = new SKBitmap(Side, Side);
        bitmap.Erase(SKColors.Red);
        using var picture = bitmap.Encode(SKEncodedImageFormat.Png, Side);
        var content = picture.ToArray();
        var hash = Convert.ToHexStringLower(SHA256.HashData(content));
        await using (var stream = new MemoryStream(content))
        {
            await HostCalls.UploadAsync(master.Link, hash, stream, CancellationToken.None);
        }

        var agent = Array.Find(master.Catalog, agent => agent.Kind == kind && agent.IsUsable)!;
        await TestContext.Current!.OutputWriter.WriteLineAsync($"{agent.Skills.Length} skills, MCP servers: {string.Join(", ", agent.Servers)}");
        await Assert.That(agent.Skills.Length + agent.Servers.Length).IsGreaterThan(0);
        var request = new TaskRequest(
            Guid.NewGuid(),
            "Which color fills the attached picture? Answer with one English word.",
            [CreateProfile(master, settings.Id, kind, model)],
            [],
            string.Empty,
            string.Empty) { Attachments = [new(hash, "square.png", "image/png", content.Length)] };
        await RunTaskAsync(master, request);
        await Assert.That(master.Observer.GetText(request.TaskId)).Contains("red", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A host on another computer is paired and works on a project of this one. Set AGENTGRID_TICKET to the line that agentgrid-node pair shows.</summary>
    /// <returns>The test.</returns>
    [Test]
    [Explicit]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RemoteHostJoins() => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        using var masterFolder = new TestFolder();
        using var repository = await TestRepository.CreateAsync();
        var settings = new NodeSettings { Port = 0 };
        new NodeStore(folder.Path).SaveSettings(settings);
        await using var host = NodeHost.TryStart(folder.Path)!;
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var local = new LocalNode(null, folder.Path, settings.Id, settings.Name, host.Endpoint);
        await using var main = new MainViewModel(new(masterFolder.Path), new(), themes, local, AvaloniaScheduler.Instance);
        main.Ticket = Environment.GetEnvironmentVariable("AGENTGRID_TICKET") ?? string.Empty;
        await main.PairAsync();
        await Assert.That(main.PairingMessage).Contains("was added");
        await Wait.UntilAsync(() => Array.TrueForAll([.. main.Hosts], static item => Array.Exists([.. item.Nodes], static node => node.IsReady)), _patience);
        main.Projects.Finder.Open();
        main.Projects.Finder.Folder = repository.Root;
        await main.Projects.Finder.UseFolderAsync();
        foreach (var node in main.Settings.Nodes)
        {
            node.Permission = PermissionLevel.AutoEdit;
            node.IsWorker = node.HostId != settings.Id;
            if (node.IsWorker == node.IsOrchestrator)
            {
                main.ToggleOrchestrator(node);
            }
        }

        main.Composer.Prompt = "Have another node create the file system.txt with the operating system it runs on, such as Windows or Linux. Then tell me what it says.";
        await main.SendAsync();
        await Assert.That(main.Error).IsEmpty();
        await WatchAsync(main.Threads[0]);
        await TestContext.Current!.OutputWriter.WriteLineAsync($"{main.Hosts[1].Name}, {main.Hosts[1].Place}: {repository.Read("system.txt")}");
        await Assert.That(main.Threads[0].Main.Phase).IsEqualTo(RunPhase.Completed);
        await Assert.That(main.Threads[0].Lanes[1].Place).Contains(main.Hosts[1].Name);
    });

    /// <summary>Reports scheduling and approval state without including provider output on timeout.</summary>
    /// <param name="master">The isolated Master connection.</param>
    /// <param name="request">The live provider task.</param>
    /// <returns>The completed task check.</returns>
    /// <exception cref="TimeoutException">The live task did not finish before the deadline.</exception>
    private static async Task RunTaskAsync(TestMaster master, TaskRequest request)
    {
        var id = request.TaskId;
        var observer = master.Observer;
        await Assert.That(master.Link.StartTask(request)).IsTrue();
        try
        {
            await Wait.UntilAsync(() => observer.GetPhase(id) is { IsFinished: true }, _patience);
        }
        catch (OperationCanceledException error)
        {
            var status = master.Status;
            throw new TimeoutException(
                $"Leader {observer.GetPhase(id)}, worker {observer.GetPhase(id, 1)}, approval pending {observer.Approval > 0}, "
                + $"running {status.Running}/{status.Capacity}, queued {status.Queued}, pressure {status.Pressure}.", error);
        }

        await Assert.That(observer.GetMessage(id)).IsEmpty();
        await Assert.That(observer.GetPhase(id)).IsEqualTo(RunPhase.Completed);
    }

    /// <summary>Waits for the end of a task, allows what its agents ask for and shows what they said.</summary>
    /// <param name="thread">The task.</param>
    /// <returns>A task that completes when the agents are done.</returns>
    private static async Task WatchAsync(ThreadViewModel thread)
    {
        var end = Stopwatch.GetTimestamp() + (long)(_patience.TotalSeconds * Stopwatch.Frequency);
        while (thread.IsActive && Stopwatch.GetTimestamp() < end)
        {
            if (thread.Approvals.Count > 0)
            {
                thread.Questions.Accept();
            }

            await Task.Delay(_interval);
        }

        foreach (var lane in thread.Lanes)
        {
            await TestContext.Current!.OutputWriter.WriteLineAsync($"{lane.Place}: {lane.PhaseText}");
            foreach (var item in lane.Items)
            {
                await TestContext.Current.OutputWriter.WriteLineAsync($"  {item.Kind}: {item.Text}");
            }
        }
    }

    /// <summary>Creates the profile of an installed agent that may edit files without asking.</summary>
    /// <param name="master">The master.</param>
    /// <param name="hostId">The host.</param>
    /// <param name="kind">The agent.</param>
    /// <param name="model">The model.</param>
    /// <returns>The profile.</returns>
    private static NodeProfile CreateProfile(TestMaster master, Guid hostId, AgentKind kind, string model)
    {
        var agent = Array.Find(master.Catalog, agent => agent.Kind == kind && agent.IsUsable)!;
        return new(hostId, agent.Id, agent.Name, model, "low", PermissionLevel.AutoEdit, string.Empty, string.Empty);
    }

    /// <summary>Runs a request to its end and allows everything it asks for.</summary>
    /// <param name="master">The master.</param>
    /// <param name="request">The request.</param>
    /// <returns>A task that ends with the run.</returns>
    private static async Task FinishAsync(TestMaster master, RunRequest request)
    {
        _ = master.Link.StartRun(request);
        using var timer = new PeriodicTimer(_interval);
        using var deadline = new CancellationTokenSource(_patience);
        while (master.Observer.GetPhase(request.RunId) is not { IsFinished: true })
        {
            if (master.Observer.Approval > 0)
            {
                master.Link.ResolveApproval(request.RunId, master.Observer.Approval, new(IsAllowed: true, []));
            }

            _ = await timer.WaitForNextTickAsync(deadline.Token);
        }

        await Assert.That(master.Observer.GetMessage(request.RunId)).IsEmpty();
        await Assert.That(master.Observer.GetPhase(request.RunId)).IsEqualTo(RunPhase.Completed);
    }
}
