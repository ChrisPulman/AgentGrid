// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Mobile;
using AgentGrid.Core.Mobile;
using AgentGrid.Mobile.Client;
using AgentGrid.Mobile.Views;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;

namespace AgentGrid.Tests;

/// <summary>Exercises the mobile picker with independent, authenticated Master listeners.</summary>
internal sealed partial class MobilePhoneTests
{
    /// <summary>Simulates the native scanner while retaining the actual phone and both TLS connections.</summary>
    /// <returns>The pairing, switching and forget checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ScanAndSwitchMasters() => HeadlessApp.RunAsync(static async () =>
    {
        const string scan = "Scan QR code";
        const string first = "First Master task";
        const string second = "Second Master task";
        const int paired = 2;
        using var phone = new TestFolder();
        using var laptop = new TestFolder();
        using var desktop = new TestFolder();
        await using var one = Listen(laptop, first);
        await using var two = Listen(desktop, second);
        using var session = new MobileSession(phone.Path, new byte[KeySize]);
        var code = "https://example.invalid";
        using var view = new PhoneView(session, () => Task.FromResult<string?>(code));
        var window = new Window { Width = Width, Height = Height, Content = view };
        try
        {
            window.Show();
            window.UpdateLayout();
            await Pictures.SaveAsync(window, "phone-scan");
            Click(view, scan);
            await Assert.That(session.Paired).IsFalse();
            code = one.Offer(false, false, false, false);
            Click(view, scan);
            await Pictures.SaveAsync(window, "phone-confirm");
            await Assert.That(one.Devices.Length).IsEqualTo(0);
            Click(view, PairAction);
            await Wait.UntilAsync(() => session.Tasks is [{ Title: first }]);
            window.UpdateLayout();
            Click(view, $"Master · 127.0.0.1:{one.Port}");
            Click(view, "Add Master");
            code = two.Offer(false, false, false, false);
            Click(view, scan);
            Click(view, PairAction);
            await Wait.UntilAsync(() => session.Tasks is [{ Title: second }]);
            await Assert.That(session.Masters.Length).IsEqualTo(paired);
            window.UpdateLayout();
            Click(view, $"Master · 127.0.0.1:{two.Port}");
            await Pictures.SaveAsync(window, "phone-masters");
            Click(view, $"Switch to 127.0.0.1:{one.Port}");
            await Wait.UntilAsync(() => session.Online && session.Tasks is [{ Title: first }]);
            Click(view, "Forget this desktop");
            Click(view, "Confirm forget this desktop");
            await Assert.That(session.Masters.Length).IsEqualTo(1);
            await Assert.That(session.Tasks[0].Title).IsEqualTo(second);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Starts an isolated Master sharing a single task.</summary>
    /// <param name="folder">Master profile.</param>
    /// <param name="title">Unique task title.</param>
    /// <returns>The running listener.</returns>
    private static MobileHost Listen(TestFolder folder, string title)
    {
        var task = new MobileTask(Guid.NewGuid(), title, "Working", true, false);
        var host = new MobileHost(folder.Path, (_, _, _) => Task.FromResult(new MobileReply { Tasks = [task] }), static () => []);
        host.Start("127.0.0.1", 0);
        return host;
    }
}
