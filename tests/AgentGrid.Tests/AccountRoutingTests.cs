// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Accounts;
using AgentGrid.App.ViewModels;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks explicit account routing against two independent paired hosts.</summary>
[NotInParallel]
internal sealed class AccountRoutingTests
{
    /// <summary>Switches hosts, verifies a fresh provider session and changes only the pending selection during work.</summary>
    /// <returns>The end-to-end routing assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SessionsStayWithTheirOriginalAccount() => HeadlessApp.RunAsync(static async () =>
    {
        const int both = 2;
        await using var first = new TestNode("Studio");
        await using var second = new TestNode("Build");
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var remote = second.Endpoint;
        SavedHost paired = new(second.Settings.Id, second.Settings.Name, remote.Hosts[0], remote.Port, remote.Fingerprint, remote.Token);
        var local = new LocalNode(null, first.Folder, first.Settings.Id, first.Settings.Name, first.Endpoint);
        await using var main = new MainViewModel(new(folder.Path), new() { Hosts = [paired] }, themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Settings.Nodes.Count == both && main.Settings.Nodes[0].IsReady && main.Settings.Nodes[1].IsReady);
        foreach (var node in (NodeViewModel[])[.. main.Settings.Nodes])
        {
            if (!node.IsOrchestrator)
            {
                main.ToggleOrchestrator(node);
            }
        }

        var studio = Preset(main, first.Settings.Id);
        var build = Preset(main, second.Settings.Id);
        await Assert.That(main.SetAccount(studio)).IsEmpty();
        main.Composer.Prompt = "Explain this feature.";
        await main.SendAsync();
        await Wait.UntilAsync(() => main.Selected is { IsActive: false, Session.Length: > 0 });
        await Assert.That(main.Selected!.HostId).IsEqualTo(first.Settings.Id);
        await Assert.That(main.NextAccount).IsNull();
        second.Driver.IsStuck = true;
        await Assert.That(main.SetAccount(build)).IsEmpty();
        main.Composer.Prompt = "Review that explanation.";
        await main.SendAsync();
        await Wait.UntilAsync(() => !second.Driver.Requests.IsEmpty && main.Selected!.IsActive);
        await Assert.That(second.Driver.Requests.ToArray()[0].SessionId).IsEmpty();
        await Assert.That(main.Selected!.HostId).IsEqualTo(second.Settings.Id);
        await Assert.That(main.AccountOwner).Contains(second.Settings.Name);
        await Assert.That(main.SetAccount(studio)).IsEmpty();
        await Assert.That(main.Selected.Leader!.HostId).IsEqualTo(second.Settings.Id);
        await Assert.That(first.Driver.Requests.Count).IsEqualTo(1);
        main.Stop();
        await Wait.UntilAsync(() => !main.Selected.IsActive);
        main.StartNew();
        main.Composer.Prompt = "Different context";
        await main.SendAsync();
        await Assert.That(main.Error).Contains("workspace changed");
        await Assert.That(first.Driver.Requests.Count).IsEqualTo(1);
    });

    /// <summary>Captures an advertised choice on one host.</summary>
    /// <param name="main">Grid under test.</param>
    /// <param name="host">Requested host.</param>
    /// <returns>A supported preset.</returns>
    private static AccountPreset Preset(MainViewModel main, Guid host)
    {
        var node = Array.Find(main.AccountChoices, item => item.HostId == host)!;
        return new(node.Name, host, node.InstallationId, FakeDriver.Model, "low");
    }
}
