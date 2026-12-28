// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Terminals;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks profile launch, permission boundaries and provider resume.</summary>
internal sealed class CliMasterTests
{
    /// <summary>Native resume operation.</summary>
    private const string Resume = "resume";

    /// <summary>Gets the test interpreter.</summary>
    private static string Shell => OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : "/bin/sh";

    /// <summary>Operates the Master against a real project terminal.</summary>
    /// <returns>The window lifetime.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LaunchAndReconnect() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var project = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(folder.Path);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1 && main.Orchestrators[0].IsReady);
        var window = new MainWindow { DataContext = main };
        window.Show();
        var model = main.Programs(node.Settings.Id, project.Path)!;
        var cli = new CliWindow(model);
        cli.Show(window);
        try
        {
            await Wait.UntilAsync(() => model.Message.Length > 0);
            await Assert.That(model.Message).Contains("allow");
            model.Select(new("Project shell", Shell, OperatingSystem.IsWindows() ? ["/d", "/q"] : []));
            model.Update(true);
            await Assert.That(model.Profiles.Length).IsEqualTo(1);
            await model.LaunchAsync();
            await Assert.That(model.Active).IsFalse();
            TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
            await model.LoadAsync();
            await model.LaunchAsync();
            await Assert.That(model.Active).IsTrue();
            await ReconnectAsync(model);
            await Pictures.SaveAsync(cli, "cli-profiles");
            TerminalConsent.Set(node.Folder, project.Path, string.Empty, false);
            await Wait.UntilAsync(() => model.Editable);
            model.Update(false);
            await Assert.That(model.Profiles).IsEmpty();
        }
        finally
        {
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            cli.Closed += (_, _) => closed.SetResult();
            cli.Close();
            await closed.Task.WaitAsync(Wait.Patience);
            window.Close();
        }
    });

    /// <summary>Only the completed native conversation may be launched from the task.</summary>
    /// <returns>The node protocol checks.</returns>
    [Test]
    internal async Task HandoffScope()
    {
        const int idBytes = 16;
        using var folder = new TestFolder();
        await using var node = new TestNode();
        var program = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "whoami.exe") : "/usr/bin/true";
        node.Store.SaveSettings(node.Settings with { Agents = [node.Settings.Agents[0] with { Path = program }] });
        await node.RestartAsync();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        var agent = master.Catalog[0];
        var profile = new NodeProfile(node.Settings.Id, agent.Id, agent.Name, string.Empty, string.Empty, PermissionLevel.Supervised, folder.Path, string.Empty);
        var session = Guid.NewGuid().ToString("D");
        var task = new TaskRequest(Guid.NewGuid(), "One turn", [profile], [], session, string.Empty);
        _ = master.Link.StartTask(task);
        await master.ReachAsync(task.TaskId, RunPhase.Completed);
        TerminalConsent.Set(node.Folder, folder.Path, string.Empty, true);
        var request = new TerminalRequest(Resume)
        {
            SessionId = new(System.Security.Cryptography.RandomNumberGenerator.GetBytes(idBytes)),
            Folder = folder.Path,
            TaskId = task.TaskId,
            NativeSession = session,
        };
        using var limit = new CancellationTokenSource(Wait.Patience);
        var denied = await HostCalls.TerminalAsync(master.Link, request with { NativeSession = Guid.NewGuid().ToString("D") }, limit.Token);
        await Assert.That(denied.Error).Contains("finished task");
        var opened = await HostCalls.TerminalAsync(master.Link, request, limit.Token);
        await Assert.That(opened.Error).IsEmpty();
        await Assert.That(opened.SessionId).IsEqualTo(request.SessionId);
        _ = await HostCalls.TerminalAsync(master.Link, request with { Operation = "close" }, limit.Token);
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(1);
    }

    /// <summary>Passes the native ID exactly once under the original environment.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task ProviderResume()
    {
        var request = new TerminalRequest(Resume) { NativeSession = Guid.NewGuid().ToString("D") };
        var agent = new AgentSpec("test", AgentKind.Codex, "Codex", Shell, new Dictionary<string, string> { ["ACCOUNT"] = "test" });
        var codex = CliHandoff.Options(agent, request);
        await Assert.That(codex.CommandLine).IsEquivalentTo(new[] { Resume, "--no-alt-screen", request.NativeSession }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(codex.Environment["ACCOUNT"]).IsEqualTo("test");
        var claude = CliHandoff.Options(agent with { Kind = AgentKind.Claude }, request);
        await Assert.That(claude.CommandLine).IsEquivalentTo(new[] { "--resume", request.NativeSession }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(() => CliHandoff.Options(agent with { Kind = AgentKind.Copilot }, request)).Throws<InvalidOperationException>();
        await Assert.That(() => CliHandoff.Options(agent with { Cloud = "remote" }, request)).Throws<InvalidOperationException>();
        await Assert.That(() => CliHandoff.Options(agent with { Arguments = ["override"] }, request)).Throws<InvalidOperationException>();
        await Assert.That(() => CliHandoff.Options(agent, request with { NativeSession = "--help" })).Throws<InvalidOperationException>();
    }

    /// <summary>Checks the process survives a polling gap and cannot be duplicated by launch.</summary>
    /// <param name="model">Terminal launcher.</param>
    /// <returns>The assertions.</returns>
    private static async Task ReconnectAsync(CliViewModel model)
    {
        const string marker = "grid-reconnected";
        var pane = model.Pane;
        pane.Input = OperatingSystem.IsWindows() ? "set GRID_MARK=grid-reconnected" : "GRID_MARK=grid-reconnected";
        await pane.SendAsync();
        model.Toggle();
        await Assert.That(pane.CanSend).IsFalse();
        await model.LaunchAsync();
        await Assert.That(model.Detached).IsTrue();
        model.Toggle();
        await model.PollAsync();
        pane.Input = OperatingSystem.IsWindows() ? "echo value-%GRID_MARK%" : "echo value-$GRID_MARK";
        await pane.SendAsync();
        await Wait.UntilAsync(() => pane.Output.Contains($"value-{marker}", StringComparison.Ordinal));
    }
}
