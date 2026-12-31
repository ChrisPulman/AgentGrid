// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Authentication;
using AgentGrid.App.Services.Mobile;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Mobile;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using ZXing;

namespace AgentGrid.Tests;

/// <summary>Checks local QR rendering, privacy and one-use pairing through the real listener.</summary>
internal sealed class MobileQrTests
{
    /// <summary>Test listener interface.</summary>
    private const string Loopback = "127.0.0.1";

    /// <summary>A revealed QR decodes to the exact ticket and redeems only once.</summary>
    /// <returns>The QR and TLS checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task DecodesAndRedeemsOnce() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var host = new MobileHost(folder.Path, static (_, _, _) => Task.FromResult(new MobileReply()), static () => []);
        host.Start(Loopback, 0);
        var window = new MobileWindow(host);
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        window.Show();
        try
        {
            var model = (MobileAccessViewModel)window.DataContext!;
            await Assert.That(window.FindControl<TextBlock>("MobileTarget")!.Text).Contains("Local testing only");
            model.MayReview = true;
            model.MayQueue = true;
            model.AllowLocalTesting = true;
            await CheckFramesAsync(window, model);
            model.Offer();
            await Assert.That(model.TicketQr).IsNull();
            var image = window.FindControl<Image>("MobileQr")!;
            await Assert.That(window.FindControl<CheckBox>("MobileQueue")!.IsEffectivelyEnabled).IsFalse();
            await Assert.That(image.IsEffectivelyVisible).IsFalse();
            model.RevealTicket = true;
            window.UpdateLayout();
            await Assert.That(image.IsEffectivelyVisible).IsTrue();
            await Assert.That(window.FindControl<TextBlock>("MobileScanInstructions")!.Text).Contains("only works on this computer");

            await Assert.That(image.Bounds.Size).IsEqualTo(model.TicketQr!.Size);

            // Decode the actual minimum-size window in memory without saving the ticket to disk.
            using var frame = window.CaptureRenderedFrame();
            await Assert.That(frame).IsNotNull();
            var decoded = Decode(frame!);
            await Assert.That(decoded == model.Ticket).IsTrue();
            await Assert.That(image.Source).IsEqualTo(model.TicketQr);
            var settings = window.FindControl<ScrollViewer>("MobileSettings")!;
            var panel = window.FindControl<StackPanel>("MobileTicketPanel")!;
            var status = window.FindControl<TextBlock>("MobileStatus")!;
            var top = panel.TranslatePoint(default, window)!.Value.Y;
            await Assert.That(settings.TranslatePoint(default, window)!.Value.Y + settings.Bounds.Height).IsLessThanOrEqualTo(top);
            await Assert.That(top + panel.Bounds.Height).IsLessThanOrEqualTo(status.TranslatePoint(default, window)!.Value.Y);
            await Assert.That(status.TranslatePoint(default, window)!.Value.Y + status.Bounds.Height).IsLessThanOrEqualTo(window.ClientSize.Height);
            var endpoint = await MobileTransport.PairAsync(decoded!, "QR phone", default);
            model.Refresh();
            await Assert.That(endpoint.DeviceId).IsEqualTo(host.Devices[0].Id);
            await Assert.That(host.Devices[0].MayReview).IsTrue();
            await Assert.That(host.Devices[0].MayAnswer).IsFalse();
            await Assert.That(model.TicketQr).IsNull();
            await Assert.That(image.Source).IsNull();
            await Assert.That(model.RevealTicket).IsFalse();
            await Assert.That(model.Ticket).IsEmpty();
            await VerifyPairedAccessAsync(window, model, settings);
            await Assert.That(async () => await MobileTransport.PairAsync(decoded!, "Replay", default)).Throws<AuthenticationException>();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Images disappear on hide, replacement, cancellation, expiry, stop and window close.</summary>
    /// <returns>The local image lifetime checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ClearsPrivateImages() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var clock = new ManualTime();
        await using var host = new MobileHost(folder.Path, static (_, _, _) => Task.FromResult(new MobileReply()), static () => [], clock);
        host.Start(Loopback, 0);
        var model = new MobileAccessViewModel(host, clock) { AllowLocalTesting = true };
        model.RevealTicket = true;
        await Assert.That(model.RevealTicket).IsFalse();
        model.Offer();
        model.RevealTicket = true;
        var first = model.TicketQr;
        model.RevealTicket = false;
        await Assert.That(model.TicketQr).IsNull();
        model.RevealTicket = true;
        await Assert.That(ReferenceEquals(first, model.TicketQr)).IsFalse();
        var oldTicket = model.Ticket;
        model.Offer();
        await Assert.That(model.TicketQr).IsNull();
        await Assert.That(model.RevealTicket).IsFalse();
        await Assert.That(async () => await MobileTransport.PairAsync(oldTicket, "Replaced", default)).Throws<AuthenticationException>();
        model.RevealTicket = true;
        model.Cancel();
        await Assert.That(model.TicketQr).IsNull();
        await Assert.That(model.Ticket).IsEmpty();
        model.Offer();
        model.RevealTicket = true;
        oldTicket = model.Ticket;
        const int pastExpiry = 11;
        clock.Advance(TimeSpan.FromMinutes(pastExpiry));
        model.Refresh();
        await Assert.That(model.TicketQr).IsNull();
        await Assert.That(model.RevealTicket).IsFalse();
        await Assert.That(async () => await MobileTransport.PairAsync(oldTicket, "Expired", default)).Throws<AuthenticationException>();
        model.Offer();
        model.RevealTicket = true;
        _ = host.Offer(false, false, false, false);
        model.Refresh();
        await Assert.That(model.TicketQr).IsNull();
        await Assert.That(model.Ticket).IsEmpty();
        model.Offer();
        model.RevealTicket = true;
        await model.StopAsync();
        await Assert.That(model.TicketQr).IsNull();
        host.Start(Loopback, 0);
        var window = new MobileWindow(host);
        window.Show();
        var editor = (MobileAccessViewModel)window.DataContext!;
        editor.AllowLocalTesting = true;
        editor.Offer();
        editor.RevealTicket = true;
        window.Close();
        await Assert.That(editor.TicketQr).IsNull();
        await Assert.That(editor.Ticket).IsEmpty();
    });

    /// <summary>Exercises independent payloads and distinguishes source-image from window decoding failures.</summary>
    /// <param name="window">The rendered pairing window.</param>
    /// <param name="model">The temporary listener.</param>
    /// <returns>The decoding checks.</returns>
    private static async Task CheckFramesAsync(MobileWindow window, MobileAccessViewModel model)
    {
        const int samples = 96;
        var missed = 0;
        var sourceMissed = 0;
        for (var sample = 0; sample < samples; sample++)
        {
            model.Offer();
            model.RevealTicket = true;
            window.UpdateLayout();
            using var capture = window.CaptureRenderedFrame();
            if (Decode(capture!) == model.Ticket)
            {
                continue;
            }

            missed++;
            sourceMissed += Decode(model.TicketQr!) == model.Ticket ? 0 : 1;
        }

        await Assert.That((missed, sourceMissed)).IsEqualTo((0, 0));
    }

    /// <summary>Reads the generated bitmap with an independent QR decoder.</summary>
    /// <param name="bitmap">The locally rendered QR bitmap.</param>
    /// <returns>The decoded payload.</returns>
    private static string? Decode(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, PngBitmapEncoderOptions.Default);
        stream.Position = 0;
        using var original = SKBitmap.Decode(stream);
        using var image = original.Copy(SKColorType.Bgra8888);
        var pixels = image.Bytes;
        try
        {
            const RGBLuminanceSource.BitmapFormat format = RGBLuminanceSource.BitmapFormat.BGRA32;
            var reader = new BarcodeReaderGeneric { Options = new() { PossibleFormats = [BarcodeFormat.QR_CODE], TryHarder = true } };
            return reader.Decode(new RGBLuminanceSource(pixels, image.Width, image.Height, format))?.Text;
        }
        finally
        {
            Array.Clear(pixels);
            Array.Clear(stream.GetBuffer());
        }
    }

    /// <summary>Checks the paired list and selection across refresh and revocation.</summary>
    /// <param name="window">Mobile settings window.</param>
    /// <param name="model">The active pairing editor.</param>
    /// <param name="settings">Scrollable settings.</param>
    /// <returns>The visual checks.</returns>
    private static async Task VerifyPairedAccessAsync(MobileWindow window, MobileAccessViewModel model, ScrollViewer settings)
    {
        var devices = window.FindControl<ListBox>("MobileDevices")!;
        devices.SelectedIndex = 0;
        var original = model.Devices;
        model.Refresh();
        await Assert.That(model.Devices).IsSameReferenceAs(original);
        settings.ScrollToEnd();
        window.UpdateLayout();
        settings.ScrollToEnd();
        window.UpdateLayout();
        await Assert.That(window.FindControl<CheckBox>("MobileQueue")!.IsEffectivelyEnabled).IsTrue();
        await Assert.That(window.FindControl<Button>("MobileRevoke")!.IsEffectivelyEnabled).IsTrue();
        var badges = new List<string?>();
        foreach (var item in devices.GetVisualDescendants())
        {
            if (item is TextBlock { IsEffectivelyVisible: true } label)
            {
                badges.Add(label.Text);
            }
        }

        await Assert.That(badges).Contains("QR phone");
        await Assert.That(badges).Contains("Steer and queue");
        await Assert.That(badges).DoesNotContain("Approvals");
        await Pictures.SaveAsync(window, "mobile-paired-access");
        model.Revoke();
        window.UpdateLayout();
        await Assert.That(devices.SelectedItem).IsNull();
        await Assert.That(model.IsEmpty).IsTrue();
        await Assert.That(window.FindControl<Button>("MobileRevoke")!.IsEffectivelyEnabled).IsFalse();
    }
}
