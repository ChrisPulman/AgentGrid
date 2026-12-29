// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Browser;
using Avalonia.Threading;

namespace AgentGrid.App.ViewModels;

/// <summary>Controls one grant for one tab.</summary>
internal sealed partial class WorkspaceBrowserViewModel
{
    /// <summary>Redacted refusal.</summary>
    private const string Refused = "ERROR Browser request denied or expired.";

    /// <summary>Maximum grant duration.</summary>
    private static readonly TimeSpan ControlLifetime = TimeSpan.FromMinutes(10);

    /// <summary>Allowed agent label characters.</summary>
    private static readonly System.Buffers.SearchValues<char> Allowed = System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 _.-");

    /// <summary>One action awaiting consent.</summary>
    private TaskCompletionSource<bool>? _decision;

    /// <summary>Grant lifetime.</summary>
    private CancellationTokenSource? _control;

    /// <summary>Gets the available names.</summary>
    public string[] NodeNames => [.. ControlNodes.Keys];

    /// <summary>Gets or sets the selected node.</summary>
    public string? ControlNode { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the owner-assigned label.</summary>
    public string AgentName { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the grant scope.</summary>
    public string Controller { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the pending action.</summary>
    public string RequestSummary { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether a grant is active.</summary>
    public bool Controlled => _control is not null;

    /// <summary>Gets whether a key is available.</summary>
    public bool ControlReady => Credential.Length != 0;

    /// <summary>Gets whether an action awaits consent.</summary>
    public bool RequestPending => _decision is not null;

    /// <summary>Gets the pinned endpoints.</summary>
    internal Dictionary<string, NodeEndpoint> ControlNodes { get; init; } = [];

    /// <summary>Gets the key for explicit copying.</summary>
    internal string Credential { get; private set; } = string.Empty;

    /// <summary>Connects a paired node to the selected tab.</summary>
    internal void GrantControl()
    {
        if (UserOnly)
        {
            Status = "Repository browsing is available only to you. Agent access is disabled.";
            return;
        }

        if (Busy || Controlled || Selected is not { Blocked: false } tab || _browser is null)
        {
            Status = "Open an unblocked page and select its tab first.";
            return;
        }

        ConnectNode(tab);
    }

    /// <summary>Ends access and dismisses outstanding requests.</summary>
    internal void RevokeControl()
    {
        if (_control is not { } grant)
        {
            return;
        }

        grant.Cancel();
        _control.Dispose();
        _control = null;
        Credential = string.Empty;
        Controller = string.Empty;
        Decide(false);
        ClearRequest();
        Raise(nameof(Controlled));
        Raise(nameof(ControlReady));
        Status = "Agent access ended.";
    }

    /// <summary>Resolves one request.</summary>
    /// <param name="allow">Whether this exact action may proceed.</param>
    internal void Decide(bool allow) => _ = _decision?.TrySetResult(allow);

    /// <summary>Checks the access request for an eligible tab.</summary>
    /// <param name="tab">Selected browser tab.</param>
    private void ConnectNode(BrowserTab tab)
    {
        const int limit = 48;
        if (ControlNode is null || !ControlNodes.TryGetValue(ControlNode, out var endpoint)
            || string.IsNullOrWhiteSpace(AgentName) || AgentName.Length > limit || AgentName.AsSpan().ContainsAnyExcept(Allowed))
        {
            Status = "Choose an online node and enter an agent name using letters, digits, spaces, dots, hyphens or underscores.";
            return;
        }

        var lifetime = new CancellationTokenSource(ControlLifetime);
        _control = lifetime;
        Controller = $"{AgentName.Trim()} on {ControlNode}  •  Tab {Tabs.IndexOf(tab) + 1}  •  {tab.Origin.GetLeftPart(UriPartial.Authority)}";
        Raise(nameof(Controlled));
        Status = "Connecting to the selected node…";
        _ = ConnectControlAsync(endpoint, tab, lifetime);
    }

    /// <summary>Clears the current decision.</summary>
    private void ClearRequest()
    {
        _decision = null;
        RequestSummary = string.Empty;
        Raise(nameof(RequestPending));
    }

    /// <summary>Serves one paired connection.</summary>
    /// <param name="endpoint">Paired node.</param>
    /// <param name="tab">Immutable target.</param>
    /// <param name="grant">Grant lifetime.</param>
    /// <returns>The session lifetime.</returns>
    private async Task ConnectControlAsync(NodeEndpoint endpoint, BrowserTab tab, CancellationTokenSource grant)
    {
        var pipe = Guid.NewGuid().ToString("N");
        var secret = Secrets.CreateToken();
        try
        {
            await BrowserRelay.RunAsync(
                endpoint,
                pipe,
                secret,
                (request, token) => Dispatcher.UIThread.InvokeAsync(async () => await DispatchControlAsync(grant, tab, request, token)),
                () => Dispatcher.UIThread.Post(static state => ((Action)state!)(), (Action)(() => ControlStarted(grant, $"{pipe}.{secret}"))),
                grant.Token);
        }
        catch (Exception error) when (Recoverable(error) || error is System.Net.Sockets.SocketException or System.Security.Authentication.AuthenticationException)
        {
            if (_control == grant)
            {
                RevokeControl();
                Status = "Browser control disconnected or expired.";
            }
        }
        finally
        {
            if (_control == grant)
            {
                RevokeControl();
            }
        }
    }

    /// <summary>Publishes the key after node readiness.</summary>
    /// <param name="grant">Current grant.</param>
    /// <param name="value">Session key.</param>
    private void ControlStarted(CancellationTokenSource grant, string value)
    {
        if (_control != grant || grant.IsCancellationRequested)
        {
            return;
        }

        Credential = value;
        Raise(nameof(ControlReady));
        Status = "Set AGENTGRID_BROWSER on the selected node using the copied key. Access expires in ten minutes.";
    }

    /// <summary>Reviews and executes one request on the desktop dispatcher.</summary>
    /// <param name="grant">Original grant.</param>
    /// <param name="tab">Original tab.</param>
    /// <param name="request">Agent arguments.</param>
    /// <param name="token">Client disconnect or timeout.</param>
    /// <returns>A bounded reply.</returns>
    private async Task<string> DispatchControlAsync(CancellationTokenSource grant, BrowserTab tab, string request, CancellationToken token)
    {
        if (Busy || grant != _control || Selected != tab || _browser is not { } browser || tab.Blocked)
        {
            return Refused;
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, grant.Token);
        Busy = true;
        try
        {
            stop.Token.ThrowIfCancellationRequested();
            var action = BrowserAction.Parse(request, tab, Width, Height);
            if (action.Kind == "status")
            {
                return $"OK {Controller}  •  {Width} × {Height}";
            }

            if (!await ReviewControlAsync(browser, tab, action, stop.Token))
            {
                return Refused;
            }

            var result = await browser.ExecuteAsync(tab, action, stop.Token);
            stop.Token.ThrowIfCancellationRequested();
            return tab.Blocked ? Refused : $"OK {result}";
        }
        catch (Exception error) when (Recoverable(error) || error is JsonException)
        {
            return Refused;
        }
        finally
        {
            ClearRequest();
            Busy = false;
        }
    }

    /// <summary>Asks for a single decision and verifies the page has not changed.</summary>
    /// <param name="browser">Browser engine.</param>
    /// <param name="tab">Granted tab.</param>
    /// <param name="action">Parsed request.</param>
    /// <param name="token">Session and client lifetime.</param>
    /// <returns>Whether it may proceed.</returns>
    private async Task<bool> ReviewControlAsync(BrowserSession browser, BrowserTab tab, BrowserAction action, CancellationToken token)
    {
        var document = tab.Loaded;
        var address = tab.Url;
        _decision = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RequestSummary = action.Summary;
        Raise(nameof(RequestPending));
        var approved = await _decision.Task.WaitAsync(token);
        ClearRequest();
        if (!approved || tab.Blocked)
        {
            return false;
        }

        await browser.LocationAsync(tab, token);
        return document == tab.Loaded && address == tab.Url && !tab.Blocked;
    }
}
