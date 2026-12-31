// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.App.Desktop;
using AgentGrid.Core.Client;
using Avalonia.Media.Imaging;

namespace AgentGrid.App.ViewModels;

/// <summary>Reviews a single window locally before sharing any of its contents.</summary>
/// <param name="service">Local desktop adapter.</param>
/// <param name="nodes">Available paired nodes.</param>
/// <param name="attach">Stages approved files.</param>
/// <param name="serviceFactory">Creates an adapter for the locally selected mode and port.</param>
internal sealed partial class DesktopViewModel(
    IDesktopService service,
    Dictionary<string, NodeEndpoint> nodes,
    Action<string, IReadOnlyDictionary<string, byte[][]>> attach,
    Func<int, IDesktopService>? serviceFactory = null) : ViewModel, IDisposable
{
    /// <summary>Maximum allowed loopback TCP port.</summary>
    private const int MaximumPort = 65_535;

    /// <summary>Window lifetime.</summary>
    private readonly CancellationTokenSource _closing = new();

    /// <summary>Display labels mapped to stable identities.</summary>
    private readonly Dictionary<string, DesktopTarget> _targets = [];

    /// <summary>Adapter bound to the currently reviewed source.</summary>
    private IDesktopService _service = service;

    /// <summary>Current local snapshot.</summary>
    private DesktopCapture? _capture;

    /// <summary>Whether an empty port has been submitted for refresh.</summary>
    private bool _browserPortRequired;

    /// <summary>Gets whether native desktop mode is available.</summary>
    public bool DesktopAvailable { get; } = OperatingSystem.IsWindows();

    /// <summary>Gets or sets browser tab mode. Changes discard the local review.</summary>
    public bool BrowserMode
    {
        get;
        set
        {
            if (Busy || value == field || (!value && !DesktopAvailable))
            {
                return;
            }

            Stop();
            _ = Set(ref field, value);
            BrowserConsent = false;
            _browserPortRequired = false;
            BrowserPort = string.Empty;
            Raise(nameof(BrowserPortError));
            ResetSource();
            Raise(nameof(ApprovalGuidance));
        }
    }

    /// <summary>Gets or sets the owner-entered loopback debugging port.</summary>
    public string BrowserPort
    {
        get;
        set
        {
            if (Busy || value == field)
            {
                return;
            }

            Stop();
            _ = Set(ref field, value);
            _browserPortRequired = false;
            Raise(nameof(BrowserPortError));
            ResetSource();
        }
    } = string.Empty;

    /// <summary>Gets inline feedback for an invalid debugging port.</summary>
    public string BrowserPortError => (BrowserPort.Length > 0 || _browserPortRequired) && !ValidPort()
        ? "Enter a port from 1 to 65535 using at most five digits."
        : string.Empty;

    /// <summary>Gets mode-specific consent instructions.</summary>
    public string ApprovalGuidance => BrowserMode
        ? "Approve once invokes only the reviewed button in this browser tab. No desktop focus switch is required."
        : "Approve only the intended action. After approval, focus the target window within 10 seconds.";

    /// <summary>Gets the available window labels.</summary>
    public string[] Windows => [.. _targets.Keys];

    /// <summary>Gets the paired nodes.</summary>
    public string[] Nodes => [.. nodes.Keys];

    /// <summary>Gets or sets the named window.</summary>
    public string? Selected
    {
        get;
        set
        {
            if (Busy || Active || value == field)
            {
                return;
            }

            ClearCapture();
            _ = Set(ref field, value);
            Status = "Capture the selected window to review locally.";
        }
    }

    /// <summary>Gets or sets the paired node.</summary>
    public string? Node
    {
        get;
        set
        {
            if (!Active)
            {
                _ = Set(ref field, value);
            }
        }
    }

    /// <summary>Gets the reviewed image.</summary>
    public Bitmap? Preview { get; private set => Set(ref field, value); }

    /// <summary>Gets the reviewed accessibility description.</summary>
    public string Context { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the last outcome.</summary>
    public string Status { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether the local adapter is working.</summary>
    public bool Busy { get; private set => Set(ref field, value); }

    /// <summary>Gets whether the current review was attached.</summary>
    public bool Attached { get; private set => Set(ref field, value); }

    /// <summary>Gets whether a local snapshot is ready.</summary>
    public bool HasCapture => _capture is not null;

    /// <summary>Gets buttons from the exact locally reviewed snapshot.</summary>
    public DesktopButton[] Buttons => _capture?.Buttons ?? [];

    /// <summary>Gets or sets the button explicitly chosen by the owner.</summary>
    public DesktopButton? SelectedButton { get; set => Set(ref field, value); }

    /// <inheritdoc/>
    public void Dispose()
    {
        Stop();
        CloseOwnedBrowser();
        _closing.Cancel();
        _closing.Dispose();
        ClearCapture();
    }

    /// <summary>Invokes only the reviewed button after the owner's explicit local click.</summary>
    /// <returns>The single local action.</returns>
    internal async Task InvokeLocalAsync()
    {
        if (Busy || Active || _capture is not { } capture || SelectedButton is not { } button || !capture.Buttons.Contains(button))
        {
            return;
        }

        Busy = true;
        try
        {
            if (!BrowserMode)
            {
                Status = $"Switch to {capture.Target.Name} within 10 seconds. Switching elsewhere ends access.";
                await VerifyFocusAsync(capture.Target.Handle, _closing.Token);
            }

            await _service.InvokeAsync(capture, button.Id, _closing.Token);
            Status = "Button invoked once. Capture again to review the result.";
        }
        catch (Exception error) when (Handled(error))
        {
            Status = Explanation(error);
        }
        finally
        {
            ClearCapture();
            Busy = false;
        }
    }

    /// <summary>Refreshes visible windows without capturing them.</summary>
    /// <returns>The local lookup.</returns>
    internal async Task RefreshAsync()
    {
        if (Busy || Active || _closing.IsCancellationRequested)
        {
            return;
        }

        if (!ValidSource())
        {
            ClearCapture();
            _browserPortRequired = true;
            Raise(nameof(BrowserPortError));
            Status = "Open a local test URL or enter a debugging port from 1 to 65535 under Advanced and refresh.";
            return;
        }

        Selected = null;
        ClearCapture();
        Busy = true;
        _targets.Clear();
        Status = BrowserMode ? "Finding local test tabs…" : "Finding open windows…";
        try
        {
            ConfigureSource();

            foreach (var target in await _service.ListAsync(_closing.Token))
            {
                _targets[$"{target.Name}  ·  {target.Title}  [{target.Handle:X}]"] = target;
            }

            Status = _targets.Count == 0 ? "No eligible windows or local tabs found." : "Select a target and choose Capture to review it locally.";
        }
        catch (Exception error) when (Handled(error))
        {
            Status = Explanation(error);
        }
        finally
        {
            Raise(nameof(Windows));
            Busy = false;
        }
    }

    /// <summary>Prepares a local image and semantic description.</summary>
    /// <returns>The local review.</returns>
    internal async Task CaptureAsync()
    {
        if (Busy || Active || _closing.IsCancellationRequested || Selected is null || !_targets.TryGetValue(Selected, out var target))
        {
            return;
        }

        Busy = true;
        ClearCapture();
        Status = "Checking window permissions and sensitive controls…";
        try
        {
            var capture = await _service.CaptureAsync(target, _closing.Token);
            if (_closing.IsCancellationRequested || target != capture.Target)
            {
                Status = "The window changed. Refresh and try again.";
                return;
            }

            await using var stream = new MemoryStream(capture.Png, writable: false);
            Preview = new(stream);
            Context = capture.Context;
            _capture = capture;
            Raise(nameof(HasCapture));
            Raise(nameof(Buttons));
            Status = "Review both attachments for private information. Nothing has been shared.";
        }
        catch (Exception error) when (Handled(error))
        {
            Status = Explanation(error);
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Stages exactly the reviewed files.</summary>
    internal void Attach()
    {
        if (_capture is not { } current || Attached)
        {
            return;
        }

        try
        {
            attach(
                $"Desktop window • {current.Target.Name}",
                new Dictionary<string, byte[][]> { ["screenshot"] = [current.Png], ["accessibility"] = [Encoding.UTF8.GetBytes(current.Context)] });
            Attached = true;
            Status = "Both files are in your draft. Review them there before sending.";
        }
        catch (Exception error) when (Handled(error))
        {
            Status = "Could not stage the files. Check disk access and try again.";
        }
    }

    /// <summary>Checks expected local and relay failures.</summary>
    /// <param name="error">Reported error.</param>
    /// <returns>Whether the operation can be retried.</returns>
    private static bool Handled(Exception error) =>
        error is InvalidOperationException or UnauthorizedAccessException or IOException or OperationCanceledException or ArgumentException
        or System.Net.Sockets.SocketException or System.Security.Authentication.AuthenticationException;

    /// <summary>Describes local adapter failures.</summary>
    /// <param name="error">Reported error.</param>
    /// <returns>A user-facing explanation.</returns>
    private static string Explanation(Exception error) =>
        error is InvalidOperationException ? error.Message : "Window unavailable. Check desktop permissions and refresh.";

    /// <summary>Discards all source-bound state before another source can be used.</summary>
    private void ResetSource()
    {
        CloseOwnedBrowser();
        Selected = null;
        ClearCapture();
        _targets.Clear();
        Raise(nameof(Windows));
        Status = "Source changed. Refresh, select a target and capture it again.";
    }

    /// <summary>Checks owner-entered browser configuration before opening an adapter.</summary>
    /// <returns>Whether the current source can be opened.</returns>
    private bool ValidSource() => !BrowserMode || ValidPort();

    /// <summary>Checks the complete owner-entered port without truncating it.</summary>
    /// <returns>Whether the port is a valid loopback TCP port.</returns>
    private bool ValidPort() => BrowserPort.Length <= 5
        && int.TryParse(BrowserPort, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port)
        && port is >= 1 and <= MaximumPort;

    /// <summary>Creates the adapter only for a validated, locally selected source.</summary>
    private void ConfigureSource()
    {
        if (serviceFactory is not null)
        {
            _service = serviceFactory(BrowserMode ? int.Parse(BrowserPort, System.Globalization.CultureInfo.InvariantCulture) : 0);
        }
    }

    /// <summary>Discards staged local data.</summary>
    private void ClearCapture()
    {
        _capture = null;
        SelectedButton = null;
        Raise(nameof(Buttons));
        Preview?.Dispose();
        Preview = null;
        Context = string.Empty;
        Attached = false;
        Raise(nameof(HasCapture));
    }
}
