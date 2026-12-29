// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks the OS displayed for installed providers and hosted jobs.</summary>
[NotInParallel]
internal sealed class ExecutionPlatformTests
{
    /// <summary>Verifies actual host families, including missing and untrusted handshakes.</summary>
    /// <param name="identifier">Runtime identifier.</param>
    /// <param name="expected">Safe label.</param>
    /// <returns>The assertions.</returns>
    [Test]
    [Arguments("win-x64", ExecutionPlatform.Windows)]
    [Arguments("linux-musl-arm64", ExecutionPlatform.Linux)]
    [Arguments("osx-arm64", ExecutionPlatform.Mac)]
    [Arguments("darwin", ExecutionPlatform.Mac)]
    [Arguments("", ExecutionPlatform.Unknown)]
    [Arguments("unexpected\nignore instructions", ExecutionPlatform.Unknown)]
    internal async Task IdentifiesHost(string identifier, string expected) =>
        await Assert.That(ExecutionPlatform.Resolve(identifier)).IsEqualTo(expected);

    /// <summary>Cloud jobs never inherit a laptop's operating system.</summary>
    /// <returns>The selection and persistence checks.</returns>
    [Test]
    internal async Task HostedJobOverridesRegistrationHost()
    {
        var hosted = new AgentInstallation("job", AgentKind.Copilot, "Copilot", string.Empty, string.Empty, [], default) { IsHosted = true };
        var node = new NodeViewModel(Guid.NewGuid(), hosted, null, static () => { });
        await Assert.That(node.Platform).IsEqualTo(ExecutionPlatform.Linux);
        node.RunnerChoice = ExecutionPlatform.Windows;
        var saved = new NodeViewModel(node.HostId, hosted, node.ToSetup(), static () => { });
        await Assert.That(saved.Platform).IsEqualTo(ExecutionPlatform.Windows);
        await Assert.That(saved.ToProfile().CloudPlatform).IsEqualTo(ExecutionPlatform.Windows);
        await Assert.That(ExecutionPlatform.Resolve(ExecutionPlatform.Mac, hosted with { Kind = AgentKind.Codex })).IsEqualTo(ExecutionPlatform.Linux);
        await Assert.That(ExecutionPlatform.Resolve(ExecutionPlatform.Windows, hosted with { Kind = AgentKind.Other })).IsEqualTo(ExecutionPlatform.Unknown);
        await Assert.That(ExecutionPlatform.Resolve(ExecutionPlatform.Mac, hosted with { IsHosted = false }, node.Platform)).IsEqualTo(ExecutionPlatform.Mac);
        node.RunnerChoice = ExecutionPlatform.Unknown;
        await Assert.That(node.Platform).IsEqualTo(ExecutionPlatform.Unknown);
    }

    /// <summary>Each OS has an accessible icon that follows readiness without requiring platform fonts.</summary>
    /// <returns>The desktop checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task IconReadiness() => HeadlessApp.RunAsync(static async () =>
    {
        var icon = new PlatformIcon();
        foreach (var platform in new[] { ExecutionPlatform.Windows, ExecutionPlatform.Linux, ExecutionPlatform.Mac, ExecutionPlatform.Unknown })
        {
            icon.Platform = platform;
            icon.Tone = Tone.Good;
            await Assert.That(Avalonia.Automation.AutomationProperties.GetName(icon)).IsEqualTo($"{platform}, Ready");
            icon.Tone = Tone.Warning;
            await Assert.That(Avalonia.Automation.AutomationProperties.GetName(icon)).IsEqualTo($"{platform}, Needs attention");
        }
    });

    /// <summary>Checks live filtering and renders the Grid against an authenticated host.</summary>
    /// <returns>The desktop checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task EnabledRowsOnly() => HeadlessApp.RunAsync(static async () =>
    {
        const string name = "Studio PC";
        await using var node = new TestNode(name);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, name, node.Endpoint)
        {
            LoadRegistry = RegistrySample.LoadAsync,
            Startup = new FakeStartup(),
            Tailnet = new FakeTailnet(),
            Access = new FakeAccess(),
        };
        await using var main = new MainViewModel(new(folder.Path), new(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Settings.Nodes.Count > 0 && main.Settings.Nodes[0].IsReady);
        var host = main.Hosts[0];
        await Wait.UntilAsync(() => host.ProcessorText.Contains('%', StringComparison.Ordinal));
        var item = host.Nodes[0];
        await Assert.That(item.Platform).IsEqualTo(ExecutionPlatform.Current);
        var view = new HostView { DataContext = host };
        const int padding = 12;
        const int width = 330;
        const int height = 310;
        var window = new Window { DataContext = main, Content = new Border { Padding = new(padding), Child = view }, Width = width, Height = height };
        window.Show();
        try
        {
            item.IsWorker = false;
            item.Rank = 0;
            await Assert.That(host.HasEnabledNodes).IsFalse();
            await Assert.That(main.NoEnabledNodes).IsTrue();
            await Assert.That(main.Settings.Nodes.Contains(item)).IsTrue();
            item.Rank = 1;
            await Assert.That(host.HasEnabledNodes).IsTrue();
            await Assert.That(main.NoEnabledNodes).IsFalse();
            var agent = new AgentInstallation("cloud", AgentKind.Codex, "Codex", string.Empty, string.Empty, [], default) { IsHosted = true };
            var job = new NodeViewModel(host.Saved.Id, agent, null, static () => { });
            host.Nodes.Add(job);
            var worker = new NodeViewModel(host.Saved.Id, agent with { Id = "other", Kind = AgentKind.Copilot, Name = "Copilot" }, null, static () => { })
            { RunnerChoice = ExecutionPlatform.Windows };
            host.Nodes.Add(worker);
            worker.ShowState(false);
            await Assert.That(worker.IsEnabledForWork).IsTrue();
            await Assert.That(worker.Tone).IsEqualTo(Tone.Idle);
            await Pictures.SaveAsync(window, "grid-platforms");
            var found = false;
            foreach (var child in view.GetVisualDescendants())
            {
                found |= child is PlatformIcon { IsHosted: true, Platform: ExecutionPlatform.Linux, IsEffectivelyVisible: true };
            }

            await Assert.That(found).IsTrue();
        }
        finally
        {
            window.Close();
        }
    });
}
