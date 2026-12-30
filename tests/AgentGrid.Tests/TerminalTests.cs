// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using AgentGrid.Core.Client;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Terminals;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises real shells through the authenticated node protocol.</summary>
internal sealed class TerminalTests
{
    /// <summary>A session identifier's length.</summary>
    private const int IdBytes = 16;

    /// <summary>The operation that starts a shell.</summary>
    private const string Create = "create";

    /// <summary>Stops a shell or cancels a pending start.</summary>
    private const string Close = "close";

    /// <summary>A delayed start cannot reopen a pane closed before its first reply.</summary>
    /// <returns>The node protocol checks.</returns>
    [Test]
    internal async Task CloseBeforeStartRetiresSession()
    {
        using var project = new TestFolder();
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await Wait.UntilAsync(() => master.Catalog.Length > 0);
        using var deadline = new CancellationTokenSource(Wait.Patience);
        TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
        var open = new TerminalRequest(Create) { SessionId = new(RandomNumberGenerator.GetBytes(IdBytes)), Folder = project.Path };
        var closed = await HostCalls.TerminalAsync(master.Link, open with { Operation = Close }, deadline.Token);
        await Assert.That(closed.Closed).IsTrue();
        var delayed = await HostCalls.TerminalAsync(master.Link, open, deadline.Token);
        await Assert.That(delayed.Closed).IsTrue();
        await Assert.That(delayed.Error).IsNotEmpty();
    }

    /// <summary>A Windows PowerShell terminal remains addressable after creation and accepts input.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PowerShellRemainsAvailableAfterStart()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var project = new TestFolder();
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await Wait.UntilAsync(() => master.Catalog.Length > 0);
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var token = deadline.Token;
        TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
        var open = new TerminalRequest(Create) { SessionId = new(RandomNumberGenerator.GetBytes(IdBytes)), Folder = project.Path, Shell = "powershell" };
        var started = await HostCalls.TerminalAsync(master.Link, open, token);
        await Assert.That(started.Error).IsEmpty();
        await Assert.That(started.SessionId).IsEqualTo(open.SessionId);
        var read = await HostCalls.TerminalAsync(master.Link, open with { Operation = "read" }, token);
        await Assert.That(read.Error).IsEmpty();
        await Assert.That(read.Closed).IsFalse();
        var send = open with { Operation = "send", Sequence = 1, Input = "Set-Content -LiteralPath terminal-ready.txt -Value ready\r" };
        var sent = await HostCalls.TerminalAsync(master.Link, send, token);
        await Assert.That(sent.Error).IsEmpty();
        await Wait.UntilAsync(() => File.Exists(Path.Combine(project.Path, "terminal-ready.txt")));
        var closed = await HostCalls.TerminalAsync(master.Link, open with { Operation = Close }, token);
        await Assert.That(closed.Error).IsEmpty();
        await Assert.That(closed.Closed).IsTrue();
    }

    /// <summary>Verifies that reconnects cannot duplicate a command or change the approved scope.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReconnectKeepsOneShellAndExecutesInputOnce()
    {
        const long nextSequence = 2;
        const int width = 80;
        const int seconds = 12;
        using var project = new TestFolder();
        await using var node = new TestNode();
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var token = deadline.Token;
        var open = new TerminalRequest(Create) { SessionId = new(RandomNumberGenerator.GetBytes(IdBytes)), Folder = project.Path };
        var send = open with { Operation = "send", Sequence = 1, Input = "echo once >> count.txt\r" };
        await using (var first = new TestMaster(node.Endpoint))
        {
            await Wait.UntilAsync(() => first.Catalog.Length > 0);
            var denied = await HostCalls.TerminalAsync(first.Link, open, token);
            await Assert.That(denied.Error).IsNotEmpty();
            TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
            var started = await HostCalls.TerminalAsync(first.Link, open, token);
            await Assert.That(started.Error).IsEmpty();
            var accepted = await HostCalls.TerminalAsync(first.Link, send, token);
            await Assert.That(accepted.NextSequence).IsEqualTo(nextSequence);
        }

        await using var next = new TestMaster(node.Endpoint);
        await Wait.UntilAsync(() => next.Catalog.Length > 0);
        var resumed = await HostCalls.TerminalAsync(next.Link, open, token);
        await Assert.That(resumed.NextSequence).IsEqualTo(nextSequence);
        var replay = await HostCalls.TerminalAsync(next.Link, send, token);
        await Assert.That(replay.Error).IsEmpty();
        var conflict = await HostCalls.TerminalAsync(next.Link, send with { Input = "exit\r" }, token);
        await Assert.That(conflict.Error).IsNotEmpty();
        var resized = await HostCalls.TerminalAsync(next.Link, open with { Operation = "resize", Columns = width }, token);
        await Assert.That(resized.Error).IsEmpty();
        var end = await HostCalls.TerminalAsync(next.Link, send with { Sequence = nextSequence, Input = "echo ready > done.txt\r" }, token);
        await Assert.That(end.Error).IsEmpty();
        await Wait.UntilAsync(() => File.Exists(Path.Combine(project.Path, "done.txt")), TimeSpan.FromSeconds(seconds));
        var lines = await File.ReadAllLinesAsync(Path.Combine(project.Path, "count.txt"), token);
        await Assert.That(lines.Length).IsEqualTo(1);
        var read = await HostCalls.TerminalAsync(next.Link, open with { Operation = "read" }, token);
        await Assert.That(read.Output).IsNotEmpty();
        var closed = await HostCalls.TerminalAsync(next.Link, open with { Operation = Close }, token);
        await Assert.That(closed.Closed).IsTrue();
        var stale = await HostCalls.TerminalAsync(next.Link, open, token);
        await Assert.That(stale.Error).IsNotEmpty();
    }

    /// <summary>Large output drops the oldest history while retaining an absolute read cursor.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ScrollbackRetainsOnlyTheTail()
    {
        const int capacity = 65_536;
        using var project = new TestFolder();
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await Wait.UntilAsync(() => master.Catalog.Length > 0);
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var token = deadline.Token;
        TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
        const string marker = "tail-marker";
        const int interval = 100;
        var data = $"{new string('x', capacity + capacity)}{Environment.NewLine}{marker}{Environment.NewLine}";
        await File.WriteAllTextAsync(Path.Combine(project.Path, "output.txt"), data, token);
        var open = new TerminalRequest(Create) { SessionId = new(RandomNumberGenerator.GetBytes(IdBytes)), Folder = project.Path };
        var shell = await HostCalls.TerminalAsync(master.Link, open, token);
        await Assert.That(shell.Error).IsEmpty();
        var command = OperatingSystem.IsWindows() ? "type output.txt\r" : "cat output.txt\r";
        var reply = await HostCalls.TerminalAsync(master.Link, open with { Operation = "send", Sequence = 1, Input = command }, token);
        var read = open with { Operation = "read" };
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(interval));
        while (!reply.Output.Contains(marker, StringComparison.Ordinal))
        {
            _ = await timer.WaitForNextTickAsync(token);
            reply = await HostCalls.TerminalAsync(master.Link, read, token);
        }

        await Assert.That(reply.Truncated).IsTrue();
        await Assert.That(reply.Output.Length).IsEqualTo(capacity);
        var next = await HostCalls.TerminalAsync(master.Link, read with { Cursor = reply.Cursor }, token);
        await Assert.That(next.Truncated).IsFalse();
        await Assert.That(next.Output).DoesNotContain(marker);
    }

    /// <summary>Rejects invalid dimensions and shell paths and rechecks grants before input.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RevocationDeniesExistingSession()
    {
        using var project = new TestFolder();
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await Wait.UntilAsync(() => master.Catalog.Length > 0);
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var token = deadline.Token;
        TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
        var open = new TerminalRequest(Create) { SessionId = new(RandomNumberGenerator.GetBytes(IdBytes)), Folder = project.Path };
        var invalid = await HostCalls.TerminalAsync(master.Link, open with { Shell = "/bin/other" }, token);
        await Assert.That(invalid.Error).IsNotEmpty();
        var badSize = await HostCalls.TerminalAsync(master.Link, open with { Rows = 0 }, token);
        await Assert.That(badSize.Error).IsNotEmpty();
        var shell = await HostCalls.TerminalAsync(master.Link, open, token);
        await Assert.That(shell.Error).IsEmpty();
        TerminalConsent.Set(node.Folder, project.Path, string.Empty, false);
        var refused = await HostCalls.TerminalAsync(master.Link, open with { Operation = "send", Input = "echo denied\r", Sequence = 1 }, token);
        await Assert.That(refused.Error).IsNotEmpty();
    }
}
