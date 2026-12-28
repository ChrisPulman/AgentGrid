// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Security;
using Avalonia.Threading;

namespace AgentGrid.App.ViewModels;

/// <summary>Approves one agent operation at a time against the live device.</summary>
internal sealed partial class TestDevicesViewModel
{
    /// <summary>Redacted failure response.</summary>
    private const string Refused = "ERROR Test device request denied.";

    /// <summary>Optional access lifetime.</summary>
    private CancellationToken _grant;

    /// <summary>Cancels the connection-owned lifetime without transferring disposal ownership.</summary>
    private Action? _stop;

    /// <summary>One outstanding owner decision.</summary>
    private TaskCompletionSource<bool>? _decision;

    /// <summary>Gets or sets the chosen worker.</summary>
    public string? AgentNode
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Stop();
            }
        }
    }

    /// <summary>Gets whether the current picture can accept input.</summary>
    public bool Ready => Connected && !Busy && !Pending && Frame is not null;

    /// <summary>Gets whether a copyable key exists.</summary>
    public bool Granted => Credential.Length > 0;

    /// <summary>Gets whether an agent request awaits approval.</summary>
    public bool Pending => _decision is not null;

    /// <summary>Gets the operation to review.</summary>
    public string Request { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the current authorization status.</summary>
    public string AgentStatus { get; private set => Set(ref field, value); } = "No agent access.";

    /// <summary>Gets the ephemeral key for deliberate copying.</summary>
    internal string Credential { get; private set; } = string.Empty;

    /// <summary>Creates a short-lived grant for one paired worker.</summary>
    internal void Grant()
    {
        if (!Ready || _client is not { } client || AgentNode is null || !nodes.TryGetValue(AgentNode, out var endpoint))
        {
            AgentStatus = "Connect a device and select a worker first.";
            return;
        }

        Stop();
        AgentStatus = "Connecting the worker…";
        _ = ConnectAsync(endpoint, client);
    }

    /// <summary>Ends access and dismisses any pending prompt.</summary>
    internal void Stop()
    {
        if (_stop is null)
        {
            return;
        }

        _stop();
        ClearGrant("Agent access ended.");
    }

    /// <summary>Answers the current prompt.</summary>
    /// <param name="allow">Whether to approve this request.</param>
    internal void Decide(bool allow) => _ = _decision?.TrySetResult(allow);

    /// <summary>Runs the authenticated pipe until revoked or consumed.</summary>
    /// <param name="endpoint">Node pinned by the owner.</param>
    /// <param name="client">Device connection.</param>
    /// <returns>The relay lifetime.</returns>
    private async Task ConnectAsync(NodeEndpoint endpoint, IDeviceConnection client)
    {
        const int minutes = 10;
        using var grant = new CancellationTokenSource(TimeSpan.FromMinutes(minutes));
        var lifetime = grant.Token;
        _grant = lifetime;
        _stop = grant.Cancel;
        var pipe = Guid.NewGuid().ToString("N");
        var secret = Secrets.CreateToken();
        try
        {
            await BrowserRelay.RunAsync(
                endpoint,
                pipe,
                secret,
                (request, token) => Dispatcher.UIThread.InvokeAsync(async () => await DispatchAsync(grant, client, request, token)),
                () => Dispatcher.UIThread.Post(static state => ((Action)state!)(), (Action)(() => Publish($"{pipe}.{secret}", lifetime))),
                grant.Token);
        }
        catch (Exception error) when (Handled(error))
        {
            if (_grant == grant.Token)
            {
                ClearGrant("Agent access disconnected or expired.");
            }
        }
        finally
        {
            if (_grant == grant.Token)
            {
                ClearGrant("Agent access ended.");
            }
        }
    }

    /// <summary>Shows a key only while the matching grant is live.</summary>
    /// <param name="key">Ephemeral capability.</param>
    /// <param name="grant">Connection lifetime.</param>
    private void Publish(string key, CancellationToken grant)
    {
        if (_grant != grant || grant.IsCancellationRequested)
        {
            return;
        }

        Credential = key;
        Raise(nameof(Granted));
        AgentStatus = "Set AGENTGRID_TEST_DEVICE privately on the chosen node. Approve each action here.";
    }

    /// <summary>Holds the exact image for the duration of a request.</summary>
    /// <param name="grant">Original permission.</param>
    /// <param name="client">Original device.</param>
    /// <param name="request">Untrusted worker request.</param>
    /// <param name="token">Remote lifetime.</param>
    /// <returns>Bounded response.</returns>
    private async Task<string> DispatchAsync(CancellationTokenSource grant, IDeviceConnection client, string request, CancellationToken token)
    {
        const string prefix = "device.";
        if (!Current(grant, client) || !request.StartsWith(prefix, StringComparison.Ordinal) || _png is not { } png)
        {
            return Refused;
        }

        var command = request[prefix.Length..];
        if (command == "status")
        {
            return "OK Connected. Each action requires owner approval.";
        }

        if (!DeviceFrame.Allows(command))
        {
            return Refused;
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, grant.Token);
        try
        {
            if (!await ReviewAsync(command, stop.Token))
            {
                return Refused;
            }

            stop.Token.ThrowIfCancellationRequested();
            if (command == FrameCommand)
            {
                const int maxRaw = (BrowserPipe.MaximumResponse - 4) / 4 * 3;
                return png.Length <= maxRaw ? $"OK {Convert.ToBase64String(png)}" : "ERROR Image too large for the agent pipe.";
            }

            _ = await client.ExecuteAsync(command, stop.Token);
            return "OK Action completed.";
        }
        catch (Exception error) when (Handled(error))
        {
            return Refused;
        }
        finally
        {
            if (_grant == grant.Token)
            {
                ClearRequest();
            }
        }
    }

    /// <summary>Checks the connection and grant generations.</summary>
    /// <param name="grant">Agent permission.</param>
    /// <param name="client">Device connection.</param>
    /// <returns>Whether review is possible.</returns>
    private bool Current(CancellationTokenSource grant, IDeviceConnection client) => Ready && _grant == grant.Token && client == _client;

    /// <summary>Pauses streaming and requests one decision.</summary>
    /// <param name="command">Validated request.</param>
    /// <param name="token">Grant and peer lifetime.</param>
    /// <returns>Owner decision.</returns>
    private async Task<bool> ReviewAsync(string command, CancellationToken token)
    {
        _decision = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var detail = command == FrameCommand ? "share this entire screenshot" : command;
        Request = $"{AgentNode} requests “{detail}” on {Target}.";
        Raise(nameof(Pending));
        Raise(nameof(Ready));
        return await _decision.Task.WaitAsync(token);
    }

    /// <summary>Removes stale worker details.</summary>
    /// <param name="message">Outcome.</param>
    private void ClearGrant(string message)
    {
        _grant = default;
        _stop = null;
        Credential = string.Empty;
        ClearRequest();
        Raise(nameof(Granted));
        AgentStatus = message;
    }

    /// <summary>Resumes live view.</summary>
    private void ClearRequest()
    {
        _decision = null;
        Request = string.Empty;
        Raise(nameof(Pending));
        Raise(nameof(Ready));
    }
}
