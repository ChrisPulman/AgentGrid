// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Forwarding;
using AgentGrid.Core.Client;
using AgentGrid.Engine.Previews;

namespace AgentGrid.App.ViewModels;

/// <summary>Reviews workspace services and owns only the editor's pending operations.</summary>
internal sealed class ServicesViewModel : ViewModel, IDisposable
{
    /// <summary>Reads the current project's online workspace targets.</summary>
    private readonly Func<WorkspaceTarget[]> _targets;

    /// <summary>Reads forwards which remain open after the editor closes.</summary>
    private readonly Func<PreviewMapping[]> _active;

    /// <summary>Lists services granted by the node owner.</summary>
    private readonly Func<WorkspaceTarget, CancellationToken, Task<int[]>> _list;

    /// <summary>Starts one explicitly requested loopback mapping.</summary>
    private readonly Func<WorkspaceTarget, int, int, CancellationToken, Task<(PreviewMapping Mapping, bool Created)>> _open;

    /// <summary>Closes a selected mapping.</summary>
    private readonly Func<PreviewMapping, Task> _close;

    /// <summary>Source of mapping lifecycle notifications.</summary>
    private readonly WorkspaceServices? _services;

    /// <summary>Pending discovery or forward operation.</summary>
    private CancellationTokenSource? _operation;

    /// <summary>Whether this editor has closed.</summary>
    private bool _disposed;

    /// <summary>Incremented when target context changes.</summary>
    private int _version;

    /// <summary>Initializes a new instance of the <see cref="ServicesViewModel"/> class.</summary>
    /// <param name="services">The project-scoped forward manager.</param>
    internal ServicesViewModel(WorkspaceServices services)
        : this(() => services.Targets, () => services.Active, services.ListAsync, services.OpenAsync, services.CloseAsync)
    {
        _services = services;
        services.Changed += OnChanged;
    }

    /// <summary>Initializes a new instance of the <see cref="ServicesViewModel"/> class with replaceable operations.</summary>
    /// <param name="targets">Current workspace targets.</param>
    /// <param name="active">Active mappings.</param>
    /// <param name="list">Granted service discovery.</param>
    /// <param name="open">Forward creation.</param>
    /// <param name="close">Forward shutdown.</param>
    internal ServicesViewModel(
        Func<WorkspaceTarget[]> targets,
        Func<PreviewMapping[]> active,
        Func<WorkspaceTarget, CancellationToken, Task<int[]>> list,
        Func<WorkspaceTarget, int, int, CancellationToken, Task<(PreviewMapping Mapping, bool Created)>> open,
        Func<PreviewMapping, Task> close) =>
        (_targets, _active, _list, _open, _close) = (targets, active, list, open, close);

    /// <summary>Gets workspace targets for the currently selected project.</summary>
    public WorkspaceTarget[] Targets { get; private set; } = [];

    /// <summary>Gets whether a workspace can be selected.</summary>
    public bool HasTargets => Targets.Length > 0;

    /// <summary>Gets or sets the exact node and native workspace.</summary>
    public WorkspaceTarget? Target
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            _version++;
            _operation?.Cancel();
            ServicePort = string.Empty;
            Approvals = [];
            Raise(nameof(ApprovalSummary));
            Raise(nameof(IsLocal));
            Ports = [];
            RemotePort = 0;
            Status = value is null ? "Choose a project with a connected node and workspace." : "Refresh to find services approved for this workspace.";
            Raise(nameof(Ports));
            Raise(nameof(HasPorts));
            RaiseState();
            if (_services is not null)
            {
                _ = DiscoverSelectionAsync(_version);
            }
        }
    }

    /// <summary>Gets whether the selected node belongs to this Master.</summary>
    public bool IsLocal => Target is { } target && _services?.IsLocal(target) == true;

    /// <summary>Gets or sets the exact local service port to authorize.</summary>
    public string ServicePort
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(ServicePortError));
            RaiseState();
        }
    } = string.Empty;

    /// <summary>Gets guidance for an invalid approval port.</summary>
    public string ServicePortError => ServicePort.Length > 0 && !TryServicePort(out _) ? "Enter a service port from 1 to 65535 using up to five digits." : string.Empty;

    /// <summary>Gets the local approvals even if the development server has stopped.</summary>
    public string ApprovalSummary => Approvals.Length == 0 ? "No ports approved yet." : $"Approved ports (including stopped services) · {string.Join(", ", Approvals)}";

    /// <summary>Gets whether the owner can approve the entered port.</summary>
    public bool CanAllow => CanList && IsLocal && TryServicePort(out var port) && !Approvals.Contains(port);

    /// <summary>Gets whether the owner can remove the entered approval.</summary>
    public bool CanRevoke => CanList && IsLocal && TryServicePort(out var port) && Approvals.Contains(port);

    /// <summary>Gets owner-approved listening services for the selected workspace.</summary>
    public int[] Ports { get; private set; } = [];

    /// <summary>Gets whether approved services are available.</summary>
    public bool HasPorts => Ports.Length > 0;

    /// <summary>Gets or sets the remote loopback service to forward.</summary>
    public int RemotePort
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(CanOpen));
            }
        }
    }

    /// <summary>Gets or sets the desired local port, with zero selecting an available port.</summary>
    public string LocalPort
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(LocalPortError));
            Raise(nameof(CanOpen));
        }
    } = "0";

    /// <summary>Gets guidance when a forward cannot use the entered port.</summary>
    public string LocalPortError => TryLocalPort(out _) ? string.Empty : "Enter 0 for automatic selection or a port from 1 to 65535 using up to five digits.";

    /// <summary>Gets the active forwards in this project.</summary>
    public PreviewMapping[] Active { get; private set; } = [];

    /// <summary>Gets whether any preview is forwarded.</summary>
    public bool HasActive => Active.Length > 0;

    /// <summary>Gets or sets the selected active forward.</summary>
    public PreviewMapping? Selected
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(CanClose));
            Raise(nameof(CanPreview));
        }
    }

    /// <summary>Gets whether a request is pending.</summary>
    public bool Busy { get; private set; }

    /// <summary>Gets whether refresh is available.</summary>
    public bool CanList => !Busy && Target is not null;

    /// <summary>Gets whether the reviewed mapping can be started.</summary>
    public bool CanOpen => CanList && Array.IndexOf(Ports, RemotePort) >= 0 && TryLocalPort(out _);

    /// <summary>Gets whether the selected active mapping can be stopped.</summary>
    public bool CanClose => !Busy && Selected is { } selected && Array.IndexOf(Active, selected) >= 0;

    /// <summary>Gets whether the selected URL can be opened.</summary>
    public bool CanPreview => PreviewUri is not null;

    /// <summary>Gets the validated loopback address of the selected active mapping.</summary>
    public Uri? PreviewUri => Selected is { } selected && Array.IndexOf(Active, selected) >= 0 ? ValidPreview(selected) : null;

    /// <summary>Gets the result of discovery or forwarding.</summary>
    public string Status { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); } = "Choose a workspace to view its services.";

    /// <summary>Gets or sets the current local owner's registrations.</summary>
    private int[] Approvals { get; set; } = [];

    /// <inheritdoc/>
    public void Dispose()
    {
        _disposed = true;
        _version++;
        if (_services is not null)
        {
            _services.Changed -= OnChanged;
        }

        _operation?.Cancel();
        _operation?.Dispose();
    }

    /// <summary>Refreshes project targets and active mappings without opening a port.</summary>
    internal void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        var targets = _targets();
        if (!Targets.AsSpan().SequenceEqual(targets))
        {
            var previous = Target;
            Targets = targets;
            Raise(nameof(Targets));
            Raise(nameof(HasTargets));
            Target = Array.Find(targets, target => target == previous) ?? (targets.Length > 0 ? targets[0] : null);
        }

        var active = _active();
        if (Active.AsSpan().SequenceEqual(active))
        {
            return;
        }

        var initial = !HasActive;
        var selected = Selected;
        Active = active;
        Raise(nameof(Active));
        Raise(nameof(HasActive));
        Selected = initial ? Active[0] : Array.Find(Active, mapping => mapping == selected);
        if (selected is not null && Selected is null && !Busy)
        {
            Status = "The selected forward is no longer active.";
        }

        RaiseState();
    }

    /// <summary>Changes one local grant without opening a forward.</summary>
    /// <param name="allow">Whether to grant access.</param>
    /// <returns>The grant change and updated service list.</returns>
    internal async Task SetApprovalAsync(bool allow)
    {
        if (!(allow ? CanAllow : CanRevoke) || Target is not { } target || _services is null || !TryServicePort(out var port))
        {
            return;
        }

        var version = _version;
        try
        {
            _services.SetApproval(target, port, allow);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Status = $"Could not change approval for port {port}. {error.Message}";
            return;
        }

        var saved = allow ? $"Port {port} approved." : $"Approval removed for port {port}.";
        await RunAsync(
        async token =>
        {
            await DiscoverAsync(target, version, token);
            if (!_disposed && Target == target && version == _version)
            {
                if (allow && Ports.Contains(port))
                {
                    RemotePort = port;
                }

                var result = Ports.Contains(port)
                    ? $"Port {port} approved. The service is listening."
                    : $"Port {port} approved. Start the server on 127.0.0.1:{port} and refresh.";
                Status = allow ? result : saved;
            }
        },
        $"{saved} Checking running services…",
        version,
        saved);
    }

    /// <summary>Queries only the currently reviewed workspace.</summary>
    /// <returns>The discovery operation.</returns>
    internal async Task ListAsync()
    {
        if (!CanList || Target is not { } target)
        {
            return;
        }

        var version = _version;
        await RunAsync(token => DiscoverAsync(target, version, token), "Checking approved services…", version);
    }

    /// <summary>Creates one forward after an explicit user action.</summary>
    /// <returns>Only the requested mapping when it is still active.</returns>
    internal async Task<PreviewMapping?> OpenAsync()
    {
        if (!CanOpen || Target is not { } target || !TryLocalPort(out var local))
        {
            return null;
        }

        PreviewMapping? opened = null;
        var remote = RemotePort;
        var version = _version;
        await RunAsync(
        async token =>
        {
            var (mapping, created) = await _open(target, remote, local, token);
            if (_disposed || token.IsCancellationRequested || version != _version || Target != target)
            {
                if (created)
                {
                    await _close(mapping);
                }

                token.ThrowIfCancellationRequested();
                return;
            }

            Refresh();
            opened = Array.Find(Active, item => item == mapping);
            if (opened is null)
            {
                Status = "This forward is no longer active. Refresh services and try again.";
                return;
            }

            Selected = opened;
            Status = "Forward ready. Open the preview or copy its loopback URL. It remains open until stopped or its workspace is removed.";
        },
        "Opening the reviewed loopback forward…",
        version);
        return opened;
    }

    /// <summary>Rechecks the selected listener before using its local address.</summary>
    /// <returns>The reviewed loopback URL if still active.</returns>
    internal Uri? CurrentPreview()
    {
        var selected = Selected;
        Refresh();
        return selected is not null && selected == Selected ? PreviewUri : null;
    }

    /// <summary>Reports clipboard feedback only for the same reviewed address.</summary>
    /// <param name="uri">Reviewed URL.</param>
    /// <param name="copied">Whether clipboard access succeeded.</param>
    internal void ReportCopy(Uri uri, bool copied)
    {
        if (!Busy && PreviewUri == uri)
        {
            Status = copied ? $"Copied {uri.AbsoluteUri}" : "Clipboard unavailable. Select and copy the address in the list.";
        }
    }

    /// <summary>Stops only the selected active mapping.</summary>
    /// <returns>The close operation.</returns>
    internal async Task CloseAsync()
    {
        if (!CanClose || Selected is not { } selected || CurrentPreview() is null)
        {
            return;
        }

        await RunAsync(
        async _ =>
        {
            await _close(selected);
            Refresh();
            Status = "The selected forward is closed.";
        },
        "Closing the selected forward…",
        _version);
    }

    /// <summary>Cancels discovery or creation while preserving established forwards.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Cancel() => _operation?.Cancel();

    /// <summary>Validates the generated browser address without accepting unrelated destinations.</summary>
    /// <param name="mapping">An active mapping.</param>
    /// <returns>The loopback URI when its port matches.</returns>
    private static Uri? ValidPreview(PreviewMapping mapping)
    {
        if (!Uri.TryCreate(mapping.Url, UriKind.Absolute, out var uri))
        {
            return null;
        }

        return uri.Scheme == Uri.UriSchemeHttp && uri.Host == "127.0.0.1" && uri.Port == mapping.LocalPort && uri.UserInfo.Length == 0 ? uri : null;
    }

    /// <summary>Distinguishes a saved decision from its subsequent service lookup.</summary>
    /// <param name="error">Request failure or cancellation.</param>
    /// <param name="saved">Previously committed approval change, if any.</param>
    /// <returns>The outcome for the workspace owner.</returns>
    private static string FailureMessage(Exception error, string? saved)
    {
        if (error is OperationCanceledException)
        {
            return saved is null ? "Cancelled. You can refresh or try again." : $"{saved} Service refresh cancelled.";
        }

        return saved is null ? $"Could not finish. {error.Message}" : $"{saved} Service refresh failed. {error.Message}";
    }

    /// <summary>Waits for selection bindings to settle before automatic discovery.</summary>
    /// <param name="version">Selected workspace generation.</param>
    /// <returns>The pending lookup.</returns>
    private async Task DiscoverSelectionAsync(int version)
    {
        await Task.Yield();
        if (!_disposed && version == _version && CanList)
        {
            await ListAsync();
        }
    }

    /// <summary>Refreshes the selected workspace without accepting stale results.</summary>
    /// <param name="target">Selected node and workspace.</param>
    /// <param name="version">Selected workspace generation.</param>
    /// <param name="token">Request cancellation.</param>
    /// <returns>The refreshed service inventory.</returns>
    private async Task DiscoverAsync(WorkspaceTarget target, int version, CancellationToken token)
    {
        var previous = RemotePort;
        Ports = [];
        Raise(nameof(Ports));
        Raise(nameof(HasPorts));
        if (IsLocal && _services?.Local is { } local)
        {
            Approvals = PreviewGrants.LocalApprovals(local.Folder, target.Folder);
            Raise(nameof(ApprovalSummary));
        }

        var ports = await _list(target, token);
        token.ThrowIfCancellationRequested();
        if (_disposed || version != _version)
        {
            return;
        }

        Ports = ports;
        Raise(nameof(Ports));
        var first = ports.Length == 0 ? 0 : ports[0];
        RemotePort = ports.Contains(previous) ? previous : first;
        Raise(nameof(HasPorts));
        var missing = Approvals.Length > 0
            ? "No approved server is listening. Start it on 127.0.0.1 and refresh."
            : "No running service found with approval for this workspace. Follow the setup steps above.";
        Status = ports.Length > 0 ? "The list shows approved services currently listening on the node." : missing;
    }

    /// <summary>Validates a concrete service port, excluding automatic allocation.</summary>
    /// <param name="port">Service port.</param>
    /// <returns>Whether the port is valid.</returns>
    private bool TryServicePort(out int port) =>
        int.TryParse(ServicePort, NumberStyles.None, CultureInfo.InvariantCulture, out port) && ServicePort.Length <= 5 && port is > 0 and <= ushort.MaxValue;

    /// <summary>Rejects signed values and out-of-range requested ports.</summary>
    /// <param name="port">The parsed port.</param>
    /// <returns>Whether the local port is usable.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryLocalPort(out int port) => int.TryParse(LocalPort, NumberStyles.None, CultureInfo.InvariantCulture, out port) && LocalPort.Length <= 5 && port is >= 0 and <= ushort.MaxValue;

    /// <summary>Updates an open editor when the workspace or forward lifecycle changes.</summary>
    /// <param name="sender">Service manager.</param>
    /// <param name="args">Change notification.</param>
    private void OnChanged(object? sender, EventArgs args)
    {
        Refresh();
        if (_disposed || Busy || _services is null)
        {
            return;
        }

        Status = _services.Status;
    }

    /// <summary>Owns a cancellable editor request and retains actionable failures.</summary>
    /// <param name="action">Requested operation.</param>
    /// <param name="status">Progress text.</param>
    /// <param name="version">Workspace context version.</param>
    /// <param name="saved">An approval change already committed before discovery began.</param>
    /// <returns>The operation lifetime.</returns>
    private async Task RunAsync(Func<CancellationToken, Task> action, string status, int version, string? saved = null)
    {
        using var operation = new CancellationTokenSource();
        _operation = operation;
        Busy = true;
        Status = status;
        Raise(nameof(Busy));
        RaiseState();
        try
        {
            await action(operation.Token);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (!_disposed && version == _version)
            {
                Status = FailureMessage(error, saved);
            }
        }
        finally
        {
            _operation = null;
            Busy = false;
            if (!_disposed)
            {
                Raise(nameof(Busy));
                RaiseState();
                if (_services is not null && version != _version && CanList)
                {
                    _ = DiscoverSelectionAsync(_version);
                }
            }
        }
    }

    /// <summary>Refreshes action availability after a request or selection change.</summary>
    private void RaiseState()
    {
        Raise(nameof(CanAllow));
        Raise(nameof(CanRevoke));
        Raise(nameof(CanList));
        Raise(nameof(CanOpen));
        Raise(nameof(CanClose));
        Raise(nameof(CanPreview));
    }
}
