// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.App.Desktop;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;
using AgentGrid.Tests.Fakes;
using Avalonia.Automation;
using Avalonia.Headless;
using SkiaSharp;

namespace AgentGrid.Tests;

/// <summary>Exercises local desktop review and explicit approval through a paired node.</summary>
[NotInParallel]
internal sealed class DesktopControlTests
{
    /// <summary>The consenting owner's window.</summary>
    private const long Owner = 900;

    /// <summary>The selected paired node.</summary>
    private const string Node = "Local";

    /// <summary>The one reviewed action.</summary>
    private const string Invoke = "desktop.invoke 1";

    /// <summary>Screenshot and accessibility file count.</summary>
    private const int AttachmentCount = 2;

    /// <summary>A button identity absent from the reviewed snapshot.</summary>
    private const int UnreviewedButtonId = 999;

    /// <summary>Browser mode never probes a default endpoint or opens a page without owner consent.</summary>
    /// <returns>The explicitly blocked startup.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task BrowserRequiresExplicitConfigurationAndConsent() => HeadlessApp.RunAsync(static async () =>
    {
        var service = new DesktopService();
        var created = 0;
        using var model = new DesktopViewModel(service, [], static (_, _) => { }, _ =>
        {
            created++;
            return service;
        }) { BrowserMode = true, LocalAddress = "https://example.com" };
        await model.RefreshAsync();
        await Assert.That(created).IsEqualTo(0);
        await Assert.That(model.BrowserPort).IsEmpty();
        await model.OpenLocalBrowserAsync();
        await Assert.That(model.Status).Contains("Approve");
        model.BrowserConsent = true;
        await model.OpenLocalBrowserAsync();
        await Assert.That(created).IsEqualTo(0);
        await Assert.That(model.BrowserPort).IsEmpty();
        await Assert.That(model.HasCapture).IsFalse();
        await Assert.That(model.Busy).IsFalse();
    });

    /// <summary>Local confirmation consumes exactly one reviewed action in either mode.</summary>
    /// <param name="browser">Whether native focus must be skipped.</param>
    /// <returns>The local invocation.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LocalConfirmationConsumesCapture(bool browser) => HeadlessApp.RunAsync(async () =>
    {
        var service = new DesktopService();
        using var model = new DesktopViewModel(service, [], static (_, _) => { })
        {
            Foreground = () => browser ? throw new InvalidOperationException("Browser must not inspect native focus.") : service.Capture.Target.Handle,
        };
        model.BrowserMode = browser;
        await CaptureAsync(model);
        await model.InvokeLocalAsync();
        await Assert.That(service.Invocations).IsEqualTo(0);
        model.SelectedButton = new(UnreviewedButtonId, "Unreviewed", "unreviewed");
        await model.InvokeLocalAsync();
        await Assert.That(service.Invocations).IsEqualTo(0);
        model.SelectedButton = model.Buttons[0];
        await model.InvokeLocalAsync();
        await Assert.That(service.Invocations).IsEqualTo(1);
        await Assert.That(model.HasCapture).IsFalse();
        await Assert.That(model.Buttons.Length).IsEqualTo(0);
        await Assert.That(model.SelectedButton).IsNull();
        await model.InvokeLocalAsync();
        await Assert.That(service.Invocations).IsEqualTo(1);
    });

    /// <summary>Browser tab handles never participate in native foreground approval.</summary>
    /// <returns>The one-shot browser exchange.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task BrowserApprovalDoesNotRequireDesktopFocus() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode();
        var service = new DesktopService();
        using var model = new DesktopViewModel(service, new() { [Node] = node.Endpoint }, static (_, _) => { })
        {
            BrowserMode = true,
            Foreground = static () => throw new InvalidOperationException("Browser approval must not query native focus."),
        };
        await GrantAsync(model);
        await model.OpenLocalBrowserAsync();
        await Assert.That(model.Active).IsTrue();
        using var timeout = new CancellationTokenSource(Wait.Patience);
        var request = CallAsync(model.Credential, Invoke, timeout.Token);
        await Wait.UntilAsync(() => model.Pending || request.IsCompleted);
        await Assert.That(model.Pending).IsTrue();
        await Assert.That(service.Invocations).IsEqualTo(0);
        model.Decide(true);
        await Assert.That(await request).Contains("OK");
        await Assert.That(service.Invocations).IsEqualTo(1);
        await Assert.That(model.Active).IsFalse();
        await Assert.That(model.Credential).IsEmpty();
    });

    /// <summary>Native local confirmation rejects another foreground and consumes stale review.</summary>
    /// <returns>The refused action.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LocalWrongForegroundConsumesReview() => HeadlessApp.RunAsync(static async () =>
    {
        var service = new DesktopService();
        using var model = new DesktopViewModel(service, [], static (_, _) => { })
        { Foreground = static () => Owner + 1, OwnerHandle = Owner };
        await CaptureAsync(model);
        model.SelectedButton = model.Buttons[0];
        await model.InvokeLocalAsync();
        await Assert.That(service.Invocations).IsEqualTo(0);
        await Assert.That(model.HasCapture).IsFalse();
        await Assert.That(model.Busy).IsFalse();
        await Assert.That(model.Status).Contains("Focus changed");
    });

    /// <summary>A port change discards source-bound captures and invalid ports never reach the adapter.</summary>
    /// <param name="port">Invalid owner input.</param>
    /// <returns>The rejected configuration.</returns>
    [Test]
    [Arguments("0")]
    [Arguments("65536")]
    [Arguments("localhost:9222")]
    [Arguments("12345x")]
    [Arguments("000001")]
    [Arguments("")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task BrowserPortChangeDiscardsCapture(string port) => HeadlessApp.RunAsync(async () =>
    {
        var service = new DesktopService();
        var created = 0;
        using var model = new DesktopViewModel(service, [], static (_, _) => { }, _ =>
        {
            created++;
            return service;
        }) { BrowserMode = true };
        await CaptureAsync(model);
        await Assert.That(model.HasCapture).IsTrue();
        model.BrowserPort = port;
        await Assert.That(model.HasCapture).IsFalse();
        await Assert.That(model.Preview).IsNull();
        await Assert.That(model.Context).IsEmpty();
        await Assert.That(model.Windows.Length).IsEqualTo(0);
        await model.RefreshAsync();
        await Assert.That(created).IsEqualTo(1);
        await Assert.That(model.Status).Contains("1 to 65535");
    });

    /// <summary>The rendered port input preserves and rejects the entire invalid entry.</summary>
    /// <returns>The input, validation and refresh checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task BrowserPortInputRejectsInvalidSuffix() => HeadlessApp.RunAsync(static async () =>
    {
        var service = new DesktopService();
        var created = 0;
        var model = new DesktopViewModel(service, [], static (_, _) => { }, _ =>
        {
            created++;
            return service;
        }) { BrowserMode = true };
        var window = new DesktopWindow(model);
        window.Show();
        try
        {
            await Wait.UntilAsync(() => !model.Busy);
            window.BrowserPortAdvanced.IsExpanded = true;
            await Wait.UntilAsync(() => window.BrowserPortInput.Focus());
            const string invalidPort = "12345x";
            window.KeyTextInput(invalidPort);
            await Wait.UntilAsync(() => model.BrowserPort == invalidPort);
            await Assert.That(window.BrowserPortInput.Text).IsEqualTo(invalidPort);
            await Assert.That(window.BrowserPortMessage.Text).Contains("1 to 65535");
            await Assert.That(AutomationProperties.GetHelpText(window.BrowserPortInput)).IsEqualTo(window.BrowserPortMessage.Text);
            await Assert.That(AutomationProperties.GetLiveSetting(window.BrowserPortMessage)).IsEqualTo(AutomationLiveSetting.Polite);
            await model.RefreshAsync();
            await Assert.That(created).IsEqualTo(0);
            window.BrowserPortInput.SelectAll();
            window.KeyTextInput("12345");
            await Wait.UntilAsync(() => model.BrowserPort == "12345");
            await Assert.That(window.BrowserPortMessage.Text).IsEmpty();
            await model.RefreshAsync();
            await Assert.That(created).IsEqualTo(1);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Capture stays local until the exact reviewed files are attached.</summary>
    /// <returns>The local review.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CaptureStagesOnlyReviewedFiles() => HeadlessApp.RunAsync(static async () =>
    {
        var service = new DesktopService();
        string? title = null;
        IReadOnlyDictionary<string, byte[][]>? files = null;
        var attachments = 0;
        using var model = new DesktopViewModel(service, [], (name, staged) =>
        {
            title = name;
            files = staged;
            attachments++;
        });
        model.Grant();
        await Assert.That(model.Active).IsFalse();
        await CaptureAsync(model);
        await Assert.That(model.HasCapture).IsTrue();
        await Assert.That(model.Preview).IsNotNull();
        await Assert.That(model.Context).IsEqualTo(service.Capture.Context);
        await Assert.That(model.Attached).IsFalse();
        await Assert.That(attachments).IsEqualTo(0);
        await Assert.That(model.Credential).IsEmpty();
        await Assert.That(model.Active).IsFalse();
        await Assert.That(service.Invocations).IsEqualTo(0);
        model.Attach();
        model.Attach();
        await Assert.That(attachments).IsEqualTo(1);
        await Assert.That(model.Attached).IsTrue();
        await Assert.That(title).IsEqualTo("Desktop window • Sample editor");
        await Assert.That(files!.Count).IsEqualTo(AttachmentCount);
        await Assert.That(files["screenshot"].Length).IsEqualTo(1);
        await Assert.That(files["screenshot"][0].SequenceEqual(service.Capture.Png)).IsTrue();
        await Assert.That(files["accessibility"].Length).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(files["accessibility"][0])).IsEqualTo(service.Capture.Context);
        await Assert.That(model.Credential).IsEmpty();
        model.Selected = null;
        await Assert.That(model.HasCapture).IsFalse();
        await Assert.That(model.Attached).IsFalse();
        await Assert.That(model.Preview).IsNull();
        await Assert.That(model.Context).IsEmpty();
    });

    /// <summary>Permission failures leave neither a snapshot nor a capability.</summary>
    /// <returns>The rejected review.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PermissionFailureCannotGrantOrAttach() => HeadlessApp.RunAsync(static async () =>
    {
        var service = new DesktopService { CaptureError = new UnauthorizedAccessException("Denied") };
        var attachments = 0;
        using var model = new DesktopViewModel(service, [], (_, _) => attachments++);
        await CaptureAsync(model);
        model.Attach();
        model.Grant();
        await Assert.That(model.Busy).IsFalse();
        await Assert.That(model.HasCapture).IsFalse();
        await Assert.That(model.Preview).IsNull();
        await Assert.That(model.Context).IsEmpty();
        await Assert.That(model.Status).Contains("permissions");
        await Assert.That(attachments).IsEqualTo(0);
        await Assert.That(model.Active).IsFalse();
        await Assert.That(model.Credential).IsEmpty();
        await Assert.That(service.Invocations).IsEqualTo(0);
    });

    /// <summary>A failed attachment can be retried without falsely marking it shared.</summary>
    /// <returns>The staging retry.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task AttachmentFailureRemainsRetryable() => HeadlessApp.RunAsync(static async () =>
    {
        var attempts = 0;
        using var model = new DesktopViewModel(new DesktopService(), [], (_, _) =>
        {
            attempts++;
            if (attempts == 1)
            {
                throw new IOException("Read only draft");
            }
        });
        await CaptureAsync(model);
        model.Attach();
        await Assert.That(model.Attached).IsFalse();
        await Assert.That(model.HasCapture).IsTrue();
        model.Attach();
        await Assert.That(model.Attached).IsTrue();
        await Assert.That(attempts).IsEqualTo(AttachmentCount);
    });

    /// <summary>Status discloses only the named app; each invocation requires an owner decision.</summary>
    /// <returns>The paired exchanges.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task DenialAllowsRetryAndApprovalConsumesGrant() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode();
        var service = new DesktopService();
        using var model = Create(service, node.Endpoint);
        await GrantAsync(model);
        await Assert.That(model.Attached).IsFalse();
        using var timeout = new CancellationTokenSource(Wait.Patience);
        var status = await CallAsync(model.Credential, "desktop.status", timeout.Token);
        await Assert.That(status).Contains("OK");
        await Assert.That(status).Contains(service.Capture.Target.Name);
        await Assert.That(status).DoesNotContain(service.Capture.Context);
        await Assert.That(model.Pending).IsFalse();
        await Assert.That(await CallAsync(model.Credential, "desktop.invoke 999", timeout.Token)).DoesNotContain("OK");
        await Assert.That(await CallAsync(model.Credential, "desktop.capture", timeout.Token)).DoesNotContain("OK");
        await Assert.That(model.Pending).IsFalse();
        await Assert.That(service.Invocations).IsEqualTo(0);
        var key = model.Credential.Split('.');
        await Assert.That(() => BrowserPipe.CallAsync(key[0], Secrets.CreateToken(), Invoke, timeout.Token)).Throws<InvalidOperationException>();
        await Assert.That(model.Pending).IsFalse();
        var denied = CallAsync(model.Credential, Invoke, timeout.Token);
        await Wait.UntilAsync(() => model.Pending || denied.IsCompleted);
        await Assert.That(model.Pending).IsTrue();
        await Assert.That(denied.IsCompleted).IsFalse();
        await Assert.That(service.Invocations).IsEqualTo(0);
        model.Decide(false);
        await Assert.That(await denied).DoesNotContain("OK");
        await Assert.That(model.Active).IsTrue();
        await Assert.That(model.Pending).IsFalse();
        var allowed = CallAsync(model.Credential, Invoke, timeout.Token);
        await Wait.UntilAsync(() => model.Pending || allowed.IsCompleted);
        await Assert.That(model.Pending).IsTrue();
        model.Decide(true);
        await Assert.That(await allowed).Contains("OK");
        await Wait.UntilAsync(() => !model.Active);
        await Assert.That(service.Invocations).IsEqualTo(1);
        await Assert.That(service.LastCapture).IsSameReferenceAs(service.Capture);
        await Assert.That(service.LastId).IsEqualTo(1);
        await Assert.That(model.Pending).IsFalse();
        await Assert.That(model.Credential).IsEmpty();
    });

    /// <summary>A native permission failure consumes approval and does not expose private errors.</summary>
    /// <returns>The refused native invocation.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task InvocationPermissionFailureRevokesGrant() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode();
        const string PrivateError = "Private native permission details";
        var service = new DesktopService { InvokeError = new UnauthorizedAccessException(PrivateError) };
        using var model = Create(service, node.Endpoint);
        await GrantAsync(model);
        using var timeout = new CancellationTokenSource(Wait.Patience);
        var request = CallAsync(model.Credential, Invoke, timeout.Token);
        await Wait.UntilAsync(() => model.Pending || request.IsCompleted);
        await Assert.That(model.Pending).IsTrue();
        model.Decide(true);
        var reply = await request;
        await Assert.That(reply).DoesNotContain("OK");
        await Assert.That(reply).DoesNotContain(PrivateError);
        await Assert.That(model.Active).IsFalse();
        await Assert.That(model.Credential).IsEmpty();
        await Assert.That(service.Invocations).IsEqualTo(0);
    });

    /// <summary>Approving from another foreground window revokes the scoped session.</summary>
    /// <returns>The rejected approval.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task WrongForegroundRevokesApproval() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode();
        var service = new DesktopService();
        var foreground = Owner;
        using var model = new DesktopViewModel(service, new() { [Node] = node.Endpoint }, static (_, _) => { })
        { Foreground = () => foreground, OwnerHandle = Owner };
        await GrantAsync(model);
        using var timeout = new CancellationTokenSource(Wait.Patience);
        var request = CallAsync(model.Credential, Invoke, timeout.Token);
        await Wait.UntilAsync(() => model.Pending || request.IsCompleted);
        await Assert.That(model.Pending).IsTrue();
        foreground = Owner + 1;
        model.Decide(true);
        await SettleAsync(request);
        await Wait.UntilAsync(() => !model.Active);
        await Assert.That(service.Invocations).IsEqualTo(0);
        await Assert.That(model.Pending).IsFalse();
        await Assert.That(model.Credential).IsEmpty();
    });

    /// <summary>Stopping or disposing revokes a waiting approval without invoking the app.</summary>
    /// <param name="dispose">Whether the owning model is closed.</param>
    /// <returns>The canceled exchange.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task StopAndDisposeRevokePending(bool dispose) => HeadlessApp.RunAsync(async () =>
    {
        await using var node = new TestNode();
        var service = new DesktopService();
        var model = Create(service, node.Endpoint);
        try
        {
            await GrantAsync(model);
            using var timeout = new CancellationTokenSource(Wait.Patience);
            var request = CallAsync(model.Credential, Invoke, timeout.Token);
            await Wait.UntilAsync(() => model.Pending || request.IsCompleted);
            await Assert.That(model.Pending).IsTrue();
            if (dispose)
            {
                model.Dispose();
            }
            else
            {
                model.Stop();
            }

            await SettleAsync(request);
            model.Decide(true);
            await Assert.That(model.Active).IsFalse();
            await Assert.That(model.Pending).IsFalse();
            await Assert.That(model.Credential).IsEmpty();
            await Assert.That(service.Invocations).IsEqualTo(0);
            if (dispose)
            {
                await Assert.That(model.HasCapture).IsFalse();
                await Assert.That(model.Preview).IsNull();
            }
        }
        finally
        {
            if (!dispose)
            {
                model.Dispose();
            }
        }
    });

    /// <summary>Constructs an owner-focused desktop model.</summary>
    /// <param name="service">Local adapter.</param>
    /// <param name="endpoint">Paired node.</param>
    /// <returns>The focused model.</returns>
    private static DesktopViewModel Create(DesktopService service, NodeEndpoint endpoint) =>
        new(service, new() { [Node] = endpoint }, static (_, _) => { }) { Foreground = () => service.Capture.Target.Handle, OwnerHandle = Owner };

    /// <summary>Reviews the first eligible window.</summary>
    /// <param name="model">Desktop model.</param>
    /// <returns>The operation.</returns>
    private static async Task CaptureAsync(DesktopViewModel model)
    {
        if (model.BrowserMode && model.BrowserPort.Length == 0)
        {
            model.BrowserPort = "9222";
        }

        await model.RefreshAsync();
        model.Selected = model.Windows[0];
        await model.CaptureAsync();
    }

    /// <summary>Starts a capability without implicitly staging the capture.</summary>
    /// <param name="model">Desktop model.</param>
    /// <returns>The operation.</returns>
    private static async Task GrantAsync(DesktopViewModel model)
    {
        await CaptureAsync(model);
        model.Node = Node;
        model.Grant();
        await Wait.UntilAsync(() => model.Ready || !model.Active);
        await Assert.That(model.Ready).IsTrue();
        await Assert.That(model.Active).IsTrue();
        await Assert.That(model.Credential).IsNotEmpty();
    }

    /// <summary>Uses the scoped capability through the real local paired relay.</summary>
    /// <param name="capability">Scoped capability.</param>
    /// <param name="request">Wire request.</param>
    /// <param name="token">Deadline.</param>
    /// <returns>The reply.</returns>
    private static Task<string> CallAsync(string capability, string request, CancellationToken token)
    {
        var credential = capability.Split('.');
        return BrowserPipe.CallAsync(credential[0], credential[1], request, token);
    }

    /// <summary>Accepts a negative reply or a closed connection after revocation.</summary>
    /// <param name="request">Pending exchange.</param>
    /// <returns>The settled exchange.</returns>
    private static async Task SettleAsync(Task<string> request)
    {
        try
        {
            await Assert.That(await request).DoesNotContain("OK");
        }
        catch (IOException)
        {
            // A revoked session may close its transport before a refusal is delivered.
        }
    }

    /// <summary>Supplies a real PNG and records only approved invocations.</summary>
    private sealed class DesktopService : IDesktopService
    {
        /// <summary>Fixture window handle.</summary>
        private const long TargetHandle = 100;

        /// <summary>Fixture process.</summary>
        private const int ProcessId = 200;

        /// <summary>Fixture process start.</summary>
        private const long Started = 300;

        /// <summary>Gets the reviewed fixture.</summary>
        internal DesktopCapture Capture { get; } = new(
            new(TargetHandle, ProcessId, Started, "Sample editor", "Reviewed document"),
            Png(),
            "Private reviewed accessibility text",
            [new(1, "Save", "save-button")]);

        /// <summary>Gets or sets a simulated permission failure.</summary>
        internal Exception? CaptureError { get; set; }

        /// <summary>Gets or sets a native invocation failure.</summary>
        internal Exception? InvokeError { get; set; }

        /// <summary>Gets the number of native invocations.</summary>
        internal int Invocations { get; private set; }

        /// <summary>Gets the exact snapshot used for invocation.</summary>
        internal DesktopCapture? LastCapture { get; private set; }

        /// <summary>Gets the selected control number.</summary>
        internal int LastId { get; private set; }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task<DesktopTarget[]> ListAsync(CancellationToken token) => Task.FromResult<DesktopTarget[]>([Capture.Target]);

        /// <inheritdoc/>
        public Task<DesktopCapture> CaptureAsync(DesktopTarget target, CancellationToken token) =>
            CaptureError is { } error ? Task.FromException<DesktopCapture>(error) : Task.FromResult(Capture);

        /// <inheritdoc/>
        public Task InvokeAsync(DesktopCapture capture, int id, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (InvokeError is { } error)
            {
                return Task.FromException(error);
            }

            Invocations++;
            LastCapture = capture;
            LastId = id;
            return Task.CompletedTask;
        }

        /// <summary>Creates a small valid image decoded by the actual desktop preview.</summary>
        /// <returns>The PNG bytes.</returns>
        private static byte[] Png()
        {
            const int dimension = 2;
            const int quality = 100;
            using var bitmap = new SKBitmap(dimension, dimension);
            bitmap.Erase(SKColors.White);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, quality);
            return data.ToArray();
        }
    }
}
