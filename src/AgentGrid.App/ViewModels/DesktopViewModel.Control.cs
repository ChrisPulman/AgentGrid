// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.InteropServices;
using AgentGrid.App.Desktop;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;
using Avalonia.Threading;

namespace AgentGrid.App.ViewModels;

/// <summary>Provides a one-use, separately approved desktop action.</summary>
internal sealed partial class DesktopViewModel
{
    /// <summary>Generic result keeps local errors private.</summary>
    private const string Denied = "ERROR Desktop action refused or expired.";

    /// <summary>Maximum time to switch to the named target.</summary>
    private static readonly TimeSpan FocusWait = TimeSpan.FromSeconds(10);

    /// <summary>One live connection.</summary>
    private CancellationTokenSource? _grant;

    /// <summary>One outstanding review.</summary>
    private TaskCompletionSource<bool>? _decision;

    /// <summary>Gets whether a connection is open.</summary>
    public bool Active => _grant is not null;

    /// <summary>Gets whether the listener is ready.</summary>
    public bool Ready => Credential.Length != 0;

    /// <summary>Gets whether approval is required.</summary>
    public bool Pending => _decision is not null;

    /// <summary>Gets the approval details.</summary>
    public string Request { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the node-local capability for explicit copying.</summary>
    internal string Credential { get; private set; } = string.Empty;

    /// <summary>Gets or sets the review window handle.</summary>
    internal long OwnerHandle { get; set; }

    /// <summary>Gets the current foreground window.</summary>
    internal Func<long> Foreground { get; init; } = static () => OperatingSystem.IsWindows() ? NativeMethods.GetForegroundWindow().ToInt64() : 0;

    /// <summary>Starts a fresh relay for one named target.</summary>
    internal void Grant()
    {
        if (Busy || Active || _capture is not { } capture || _closing.IsCancellationRequested)
        {
            return;
        }

        if (capture.Buttons.Length == 0 || Node is null || !nodes.TryGetValue(Node, out var endpoint))
        {
            Status = "Choose an online node and capture a window with an available button.";
            return;
        }

        const int minutes = 10;
        var lifetime = new CancellationTokenSource(TimeSpan.FromMinutes(minutes));
        _grant = lifetime;
        Raise(nameof(Active));
        Status = "Connecting to the selected node…";
        _ = ConnectAsync(endpoint, capture, lifetime);
    }

    /// <summary>Revokes access including pending approvals.</summary>
    internal void Stop()
    {
        if (_grant is not { } grant)
        {
            return;
        }

        grant.Cancel();
        _grant.Dispose();
        _grant = null;
        End("Desktop access ended.");
    }

    /// <summary>Answers exactly one pending request.</summary>
    /// <param name="allow">Owner decision.</param>
    internal void Decide(bool allow) => _ = _decision?.TrySetResult(allow);

    /// <summary>Looks up only a button from the reviewed capture.</summary>
    /// <param name="capture">Local review.</param>
    /// <param name="request">Node command.</param>
    /// <returns>The matching button, if any.</returns>
    private static DesktopButton? Lookup(DesktopCapture capture, string request)
    {
        const string prefix = "desktop.invoke ";
        if (request.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(request.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0)
        {
            foreach (var button in capture.Buttons)
            {
                if (button.Id == id)
                {
                    return button;
                }
            }
        }

        return null;
    }

    /// <summary>Runs the authenticated pipe until revoked or consumed.</summary>
    /// <param name="endpoint">Node pinned by the owner.</param>
    /// <param name="capture">Window under review.</param>
    /// <param name="grant">Relay lifetime.</param>
    /// <returns>The relay lifetime.</returns>
    private async Task ConnectAsync(NodeEndpoint endpoint, DesktopCapture capture, CancellationTokenSource grant)
    {
        var pipe = Guid.NewGuid().ToString("N");
        var secret = Secrets.CreateToken();
        try
        {
            await BrowserRelay.RunAsync(
                endpoint,
                pipe,
                secret,
                (request, token) => Dispatcher.UIThread.InvokeAsync(async () => await DispatchAsync(grant, capture, request, token)),
                () => Dispatcher.UIThread.Post(static state => ((Action)state!)(), (Action)(() => Publish(grant, $"{pipe}.{secret}"))),
                grant.Token);
        }
        catch (Exception error) when (Handled(error))
        {
            if (_grant == grant)
            {
                End("Desktop access disconnected or expired.");
            }
        }
        finally
        {
            if (_grant == grant)
            {
                End("Desktop access ended.");
            }

            grant.Dispose();
        }
    }

    /// <summary>Shows a key only while the matching grant is live.</summary>
    /// <param name="grant">Connection lifetime.</param>
    /// <param name="key">Ephemeral capability.</param>
    private void Publish(CancellationTokenSource grant, string key)
    {
        if (_grant != grant || grant.IsCancellationRequested)
        {
            return;
        }

        Credential = key;
        Raise(nameof(Ready));
        Status = "Set AGENTGRID_DESKTOP on the selected node. Access expires after one approval or ten minutes.";
    }

    /// <summary>Asks for an exact button and window before consuming the grant.</summary>
    /// <param name="grant">Original session.</param>
    /// <param name="capture">Reviewed controls.</param>
    /// <param name="request">Untrusted node command.</param>
    /// <param name="token">Peer lifetime.</param>
    /// <returns>Redacted outcome.</returns>
    private async Task<string> DispatchAsync(CancellationTokenSource grant, DesktopCapture capture, string request, CancellationToken token)
    {
        if (_grant != grant || grant.IsCancellationRequested || token.IsCancellationRequested)
        {
            return Denied;
        }

        if (request == "desktop.status")
        {
            return $"OK {capture.Target.Name} • one button approval available";
        }

        if (Lookup(capture, request) is not { } button)
        {
            return Denied;
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, grant.Token);
        try
        {
            _decision = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Request = $"{Node} requests button {button.Id} “{button.Name}” in {Selected}";
            Raise(nameof(Pending));
            if (!await _decision.Task.WaitAsync(stop.Token) || _grant != grant)
            {
                return Denied;
            }

            ClearDecision();
            Busy = true;
            ClearCapture();
            await PrepareApprovedActionAsync(capture, stop.Token);

            stop.Token.ThrowIfCancellationRequested();
            await _service.InvokeAsync(capture, button.Id, stop.Token);
            stop.Token.ThrowIfCancellationRequested();
            End("Button invoked. Access ended. Capture again to see the result.");
            return "OK Button invoked.";
        }
        catch (Exception error) when (Handled(error))
        {
            if (_grant == grant)
            {
                End(Explanation(error));
            }

            return Denied;
        }
        finally
        {
            if (_grant == grant)
            {
                ClearDecision();
                Busy = false;
            }
        }
    }

    /// <summary>Applies native focus protections only to native desktop targets.</summary>
    /// <param name="capture">The reviewed target.</param>
    /// <param name="token">The approval lifetime.</param>
    /// <returns>The mode-specific foreground check.</returns>
    private Task PrepareApprovedActionAsync(DesktopCapture capture, CancellationToken token)
    {
        if (BrowserMode)
        {
            Status = "Invoking the approved browser button once…";
            return Task.CompletedTask;
        }

        Status = $"Switch to {capture.Target.Name} within 10 seconds. Switching elsewhere ends access.";
        return VerifyFocusAsync(capture.Target.Handle, token);
    }

    /// <summary>Requires the owner to foreground the named window directly.</summary>
    /// <param name="handle">Expected window handle.</param>
    /// <param name="token">Approval lifetime.</param>
    /// <returns>The focus check.</returns>
    /// <exception cref="InvalidOperationException">The target lost focus.</exception>
    private async Task VerifyFocusAsync(long handle, CancellationToken token)
    {
        const int interval = 100;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(FocusWait);
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(interval));
        while (Foreground() is var current && current != handle)
        {
            if (current == 0 || current != OwnerHandle)
            {
                throw new InvalidOperationException("Focus changed to another window. Access ended.");
            }

            _ = await timer.WaitForNextTickAsync(deadline.Token);
        }
    }

    /// <summary>Disables all requests immediately, allowing the final reply to drain.</summary>
    /// <param name="message">Owner outcome.</param>
    private void End(string message)
    {
        const int drainSeconds = 2;
        _grant?.CancelAfter(TimeSpan.FromSeconds(drainSeconds));
        _grant = null;
        Busy = false;
        Credential = string.Empty;
        ClearDecision();
        Raise(nameof(Active));
        Raise(nameof(Ready));
        Status = message;
    }

    /// <summary>Dismisses the current approval.</summary>
    private void ClearDecision()
    {
        _decision = null;
        Request = string.Empty;
        Raise(nameof(Pending));
    }

    /// <summary>Windows focus APIs.</summary>
    private static partial class NativeMethods
    {
        /// <summary>Reads the foreground window without changing focus.</summary>
        /// <returns>The foreground handle.</returns>
        [LibraryImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static partial nint GetForegroundWindow();
    }
}
