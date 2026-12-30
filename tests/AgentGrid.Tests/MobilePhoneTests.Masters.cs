// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Mobile;
using AgentGrid.Core.Mobile;
using AgentGrid.Core.Security;
using AgentGrid.Mobile.Client;
using AgentGrid.Mobile.Views;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace AgentGrid.Tests;

/// <summary>Exercises the mobile picker with independent, authenticated Master listeners.</summary>
internal sealed partial class MobilePhoneTests
{
    /// <summary>Android setup is reachable after pairing and never enables alerts without the user's tap.</summary>
    /// <returns>The notification surface assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task AndroidNotifications() => HeadlessApp.RunAsync(static async () =>
    {
        using var phone = new TestFolder();
        using var session = new MobileSession(
            phone.Path,
            new byte[KeySize],
            static (_, _, _) => TestEndpointAsync(),
            static (_, _, _) => Task.FromResult(new MobileReply()));
        await session.PairAsync(Ticket, PhoneName, default);
        using var view = new PhoneView(session, androidFolder: phone.Path);
        var window = new Window { Width = Width, Height = Height, Content = view };
        var enabled = false;
        view.EnableAlertsRequested += (_, _) => enabled = true;
        try
        {
            window.Show();
            window.UpdateLayout();
            Click(view, "Device settings");
            window.UpdateLayout();
            var panel = view.FindDescendantOfType<Expander>()!;
            await Assert.That(panel.IsExpanded).IsFalse();
            panel.IsExpanded = true;
            window.UpdateLayout();
            await Assert.That(FindAction(view, "Choose google-services.json").IsEffectivelyVisible).IsTrue();
            await Pictures.SaveAsync(window, "phone-notifications");
            await Assert.That(enabled).IsFalse();
            Click(view, "Enable alerts");
            await Assert.That(enabled).IsTrue();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Real phones reject desktop-local codes and only open a fixed store destination on request.</summary>
    /// <returns>Pairing screen checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PhoneNetworkGuide() => HeadlessApp.RunAsync(static async () =>
    {
        const int port = 47_831;
        using var phone = new TestFolder();
        using var session = new MobileSession(phone.Path, new byte[KeySize]);
        var code = PairingTicket.Create(["127.0.0.1"], port, "test-pin").ToString();
        Uri? opened = null;
        using var view = new PhoneView(session, () => Task.FromResult<string?>(code)) { OpenStore = Open };
        Task<bool> Open(Uri address)
        {
            opened = address;
            return Task.FromResult(true);
        }

        var window = new Window { Width = Width, Height = Height, Content = view };
        try
        {
            window.Show();
            window.UpdateLayout();
            await Pictures.SaveAsync(window, "phone-network");
            Click(view, "Scan QR code");
            await Assert.That(HasLabel(view, "points to this phone")).IsTrue();
            await Assert.That(opened).IsNull();
            await Pictures.SaveAsync(window, "phone-loopback");
            Click(view, "Get Tailscale on Google Play");
            await Assert.That(opened?.AbsoluteUri).IsEqualTo("https://play.google.com/store/apps/details?id=com.tailscale.ipn");
            var inputs = new List<TextBox>();
            foreach (var child in view.GetVisualDescendants())
            {
                if (child is TextBox input)
                {
                    inputs.Add(input);
                }
            }

            inputs[0].Text = PhoneName;
            inputs[1].Text = code;
            Click(view, PairAction);
            await Assert.That(inputs[1].Text).IsEmpty();
            await Assert.That(session.Paired).IsFalse();
            code = PairingTicket.Create(["100.100.10.20"], port, "test-pin").ToString();
            Click(view, "Scan QR code");
            await Assert.That(HasLabel(view, "100.100.10.20")).IsTrue();
            await Assert.That(session.Paired).IsFalse();
        }
        finally
        {
            window.Close();
        }
    });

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
        using var view = new PhoneView(session, () => Task.FromResult<string?>(code)) { AllowLocalPairing = true };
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
            await Wait.UntilAsync(() => HasLabel(view, "Add Master"));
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
            Click(view, "Device settings");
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

    /// <summary>Looks for a visible pairing instruction.</summary>
    /// <param name="view">Phone surface.</param>
    /// <param name="text">Expected fragment.</param>
    /// <returns>Whether the text is attached.</returns>
    private static bool HasLabel(PhoneView view, string text)
    {
        foreach (var child in view.GetVisualDescendants())
        {
            if (child is TextBlock label && label.Text?.Contains(text, StringComparison.Ordinal) == true)
            {
                return true;
            }
        }

        return false;
    }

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
