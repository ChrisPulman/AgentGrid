// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;

namespace AgentGrid.Tests;

/// <summary>Tests the trusted device list and pairing controls.</summary>
[NotInParallel]
internal sealed class DevicesMasterTests
{
    /// <summary>The number of initially trusted devices.</summary>
    private const int InitialCount = 2;

    /// <summary>The number of trusted devices after an additional pairing.</summary>
    private const int RefreshedCount = 3;

    /// <summary>The size of the test window.</summary>
    private const int WindowSize = 800;

    /// <summary>Refresh and revocation preserve an outstanding one-use code and distinguish duplicate names.</summary>
    /// <param name="theme">The application theme.</param>
    /// <returns>The headless test.</returns>
    [Test]
    [Arguments(ThemeChoice.Light)]
    [Arguments(ThemeChoice.Dark)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task DevicesAreManaged(ThemeChoice theme) => HeadlessApp.RunAsync(async () =>
    {
        const string FirstHash = "first-private-token-hash";
        const string SecondHash = "second-private-token-hash";
        using var themes = new ThemeService(Application.Current!, theme);
        await using var node = new TestNode();
        var first = new TrustedMaster("Studio", FirstHash, DateTimeOffset.UnixEpoch);
        var second = new TrustedMaster("Studio", SecondHash, DateTimeOffset.UnixEpoch.AddDays(1));
        node.Store.SaveMasters([first, second]);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint) { Access = new FakeAccess() };
        var settings = new SettingsViewModel(local, new FakeTailnet());
        var masters = settings.Masters!;
        masters.Load();
        await Assert.That(masters.Items.Count).IsEqualTo(InitialCount);
        await Assert.That(masters.Items[0].DeviceId).IsNotEqualTo(masters.Items[1].DeviceId);
        await Assert.That(masters.Items[0].DeviceId).DoesNotContain(FirstHash);
        await Assert.That(masters.Items[0].Status).IsEqualTo("Offline");
        await Assert.That(masters.Items[0].Detail).Contains("Paired");

        var view = new LocalNodeView { DataContext = settings };
        var scroll = new ScrollViewer { Content = view };
        var window = new Window { Content = scroll, Width = WindowSize, Height = WindowSize };
        window.Show();
        window.UpdateLayout();
        scroll.ScrollToEnd();
        await Pictures.SaveAsync(window, $"issue-69-trusted-devices-{theme}");
        var refresh = view.FindControl<Button>("RefreshDevices");
        await Assert.That(refresh).IsNotNull();
        await Assert.That(AutomationProperties.GetName(refresh!)).IsEqualTo("Refresh trusted devices");
        await Assert.That(refresh!.Focus()).IsTrue();
        await masters.CreateCodeAsync();
        var code = masters.Code;
        var shortCode = masters.ShortCode;
        var message = masters.Message;
        await Assert.That(code).IsNotEmpty();
        var third = new TrustedMaster("Laptop", "third-private-token-hash", DateTimeOffset.UnixEpoch.AddDays(InitialCount));
        node.Store.SaveMasters([first, second, third]);
        refresh.Command!.Execute(null);
        await Assert.That(masters.Items.Count).IsEqualTo(RefreshedCount);
        await Assert.That(masters.Code).IsEqualTo(code);
        await Assert.That(masters.ShortCode).IsEqualTo(shortCode);
        await Assert.That(masters.Message).IsEqualTo(message);
        masters.Items[0].Revoke();
        await Assert.That(node.Store.LoadMasters()).IsEquivalentTo([second, third]);
        await Assert.That(masters.Items.Count).IsEqualTo(InitialCount);
        await Assert.That(masters.Code).IsEqualTo(code);
        await Assert.That(masters.ShortCode).IsEqualTo(shortCode);
        await Assert.That(masters.Message).IsEqualTo(message);
        window.Close();
    });
}
