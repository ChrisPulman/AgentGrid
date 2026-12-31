// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net.Sockets;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks profile separation and guidance when the local node is unavailable.</summary>
internal sealed class NodeSetupGuidanceTests
{
    /// <summary>Changing product also changes the instructions and available inputs.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task ExplainsProfileSignIn()
    {
        using var folder = new TestFolder();
        var agents = new LocalAgentsViewModel(new NodeStore(folder.Path), RegistrySample.LoadAsync);
        await Assert.That(agents.ProfileHelp).Contains("CLAUDE_CONFIG_DIR").And.Contains("claude auth login");
        agents.Kind = AgentKind.Codex;
        await Assert.That(agents.ProfileHelp).Contains("CODEX_HOME").And.Contains("codex login status");
        await Assert.That(agents.HasHome).IsTrue();
        agents.Kind = AgentKind.Other;
        await Assert.That(agents.HasHome).IsFalse();
        await Assert.That(agents.ProfileHelp).Contains("agentgrid-node agent add");
    }

    /// <summary>Only the profile folder can appear alongside an installed agent.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task DisplaysOnlyProfileLocation()
    {
        using var folder = new TestFolder();
        var agents = new LocalAgentsViewModel(new NodeStore(folder.Path), RegistrySample.LoadAsync);
        var environment = new Dictionary<string, string> { ["CODEX_HOME"] = folder.Path, ["OTHER_VALUE"] = "private" };
        var spec = new AgentSpec("fixture", AgentKind.Codex, "Work", "codex", environment);
        var entry = new LocalAgentViewModel(spec, true, true, agents);
        await Assert.That(entry.ProfileFolder).IsEqualTo(folder.Path);
        await Assert.That(entry.Detail).DoesNotContain("private");
        await Assert.That(new LocalAgentViewModel(spec with { Kind = AgentKind.Claude }, true, true, agents).ProfileFolder).IsEmpty();
    }

    /// <summary>Reports a port conflict separately from permissions and profile failures.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task GivesActionableRecoverySteps()
    {
        const string Hidden = "hidden";
        var conflict = new SocketException((int)SocketError.AddressAlreadyInUse);
        await Assert.That(SettingsViewModel.DescribeNodeFailure(conflict)).Contains("agentgrid-node listen 127.0.0.1");
        await Assert.That(SettingsViewModel.DescribeNodeFailure(new UnauthorizedAccessException(Hidden))).DoesNotContain(Hidden);
        await Assert.That(SettingsViewModel.DescribeNodeFailure(new InvalidDataException())).Contains("Diagnostics and repair");
        var local = AgentGrid.App.App.OpenNode(null, out var message, static _ => throw new System.Security.Cryptography.CryptographicException(Hidden));
        await Assert.That(local).IsNull();
        await Assert.That(message).Contains("certificate");
        await Assert.That(message).DoesNotContain(Hidden);
    }

    /// <summary>Checks the rendered profile picker follows the product without changing project settings.</summary>
    /// <returns>The desktop checks.</returns>
    [Test]
    [NotInParallel]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ProfilePickerFollowsProduct() => HeadlessApp.RunAsync(static async () =>
    {
        const int Width = 720;
        const int Height = 490;
        const double CenterOffset = 245;
        await using var node = new TestNode("Studio");
        var local = new LocalNode(null, node.Folder, node.Settings.Id, "Studio", node.Endpoint)
        { Startup = new FakeStartup(), Tailnet = new FakeTailnet(), Access = new FakeAccess() };
        var settings = new SettingsViewModel(local, local.Tailnet);
        var view = new LocalNodeView { DataContext = settings };
        var scroll = new ScrollViewer { Content = view };
        var window = new Window { Content = scroll, Width = Width, Height = Height };
        window.Show();
        try
        {
            var agents = settings.Agents!;
            agents.Kind = AgentKind.Codex;
            var browse = view.FindControl<Button>("ProfileBrowse")!;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var point = browse.TranslatePoint(default, view)!.Value;
            scroll.Offset = new(0, point.Y - CenterOffset);
            await Pictures.SaveAsync(window, "agent-profile");
            await Assert.That(browse.IsEffectivelyVisible).IsTrue();
            await Assert.That(point.X + browse.Bounds.Width).IsLessThanOrEqualTo(view.Bounds.Width);
            agents.CreateProfile = true;
            agents.Name = "Codex Work";
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            await Assert.That(browse.IsEffectivelyVisible).IsFalse();
            await Assert.That(agents.IsCodex).IsFalse();
            await Pictures.SaveAsync(window, "account-profile");
            agents.Program = Environment.ProcessPath;
            agents.Add();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            await Assert.That(agents.SetupCommand).Contains("agentgrid-node agent login");
            await Assert.That(agents.Items[^1].IsEnabled).IsFalse();
            await Pictures.SaveAsync(window, "account-added");
            agents.Kind = AgentKind.Other;
            Dispatcher.UIThread.RunJobs();
            await Assert.That(browse.IsEffectivelyVisible).IsFalse();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Startup failures stay visible during the first run and on the settings page.</summary>
    /// <returns>The desktop checks.</returns>
    [Test]
    [NotInParallel]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ExplainsUnavailableLocalNode() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var settings = main.Settings;
        await Assert.That(settings.HasNodeProblem).IsFalse();
        settings.NodeProblem = SettingsViewModel.DescribeNodeFailure(new SocketException((int)SocketError.AddressAlreadyInUse));
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Pictures.SaveAsync(window, "node-port-conflict");
            await Assert.That(window.FindControl<TextBlock>("LocalStartupWarning")!.IsEffectivelyVisible).IsTrue();
            settings.SetUpLeader();
            await Pictures.SaveAsync(window, "node-recovery");
            await Assert.That(settings.IsOpen).IsTrue();
        }
        finally
        {
            window.Close();
        }
    });
}
