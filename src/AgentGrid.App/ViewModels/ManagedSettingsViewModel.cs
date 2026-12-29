// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Reads effective managed settings from an explicitly selected paired host.</summary>
internal sealed class ManagedSettingsViewModel : ViewModel, IDisposable
{
    /// <summary>The displayed host identity length.</summary>
    private const int HostPrefixLength = 8;

    /// <summary>The captured project scope.</summary>
    private readonly ProjectInfo _project;

    /// <summary>Resolves current online pinned endpoints.</summary>
    private readonly Func<Dictionary<string, NodeEndpoint>> _online;

    /// <summary>Maps displayed hosts to their project folders.</summary>
    private readonly Dictionary<string, string> _folders;

    /// <summary>Reads an authenticated effective report.</summary>
    private readonly Func<NodeEndpoint, Guid, string, CancellationToken, Task<ManagedReport>> _read;

    /// <summary>The active request, cancelled on scope changes or close.</summary>
    private CancellationTokenSource? _request;

    /// <summary>Whether this window has closed.</summary>
    private bool _disposed;

    /// <summary>Initializes a new instance of the <see cref="ManagedSettingsViewModel"/> class.</summary>
    /// <param name="main">The desktop whose selected project is captured.</param>
    internal ManagedSettingsViewModel(MainViewModel main)
        : this(main.Projects.Selected.Info, main.OnlineNodes, Folders(main), ManagedSettingsClient.ReadAsync)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ManagedSettingsViewModel"/> class.</summary>
    /// <param name="project">The fixed project.</param>
    /// <param name="online">Current online endpoints.</param>
    /// <param name="folders">Host project folders.</param>
    /// <param name="read">The report transport.</param>
    internal ManagedSettingsViewModel(
        ProjectInfo project,
        Func<Dictionary<string, NodeEndpoint>> online,
        Dictionary<string, string> folders,
        Func<NodeEndpoint, Guid, string, CancellationToken, Task<ManagedReport>> read)
    {
        _project = project;
        _online = online;
        _folders = folders;
        _read = read;
        foreach (var host in online().Keys)
        {
            Hosts.Add(host);
        }

        Status = Hosts.Count == 0 ? "No paired host is online. Reconnect a host and reopen this window." : "Choose a host to read its effective settings.";
        Machine = project.Id == Guid.Empty;
    }

    /// <summary>Gets the captured project display name.</summary>
    public string ProjectName => _project.Id == Guid.Empty ? "No project selected" : _project.Name;

    /// <summary>Gets the explicitly selectable online hosts.</summary>
    public ObservableCollection<string> Hosts { get; } = [];

    /// <summary>Gets the effective setting values and their winning sources.</summary>
    public ObservableCollection<ManagedSetting> Settings { get; } = [];

    /// <summary>Gets active sources in the order returned by the host.</summary>
    public ObservableCollection<string> Sources { get; } = [];

    /// <summary>Gets or sets the chosen host, refreshing its report immediately.</summary>
    public string? Host
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                _ = RefreshAsync();
            }
        }
    }

    /// <summary>Gets or sets whether only machine settings are inspected.</summary>
    public bool Machine
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                _ = RefreshAsync();
            }
        }
    }

    /// <summary>Gets the latest response or recovery instruction.</summary>
    public string Status { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether the current report is loading.</summary>
    public bool Busy { get; private set => Set(ref field, value); }

    /// <summary>Gets whether a project scope is available.</summary>
    public bool HasProject => _project.Id != Guid.Empty;

    /// <inheritdoc/>
    public void Dispose()
    {
        _disposed = true;
        _request?.Cancel();
        _request?.Dispose();
        _request = null;
    }

    /// <summary>Refreshes the chosen scope and discards superseded replies.</summary>
    /// <returns>The completion of the request.</returns>
    internal async Task RefreshAsync()
    {
        CancelRequest();
        _request = null;
        Settings.Clear();
        Sources.Clear();
        Busy = false;
        if (_disposed || !TryScope(out var endpoint, out var project, out var folder))
        {
            return;
        }

        using var request = new CancellationTokenSource();
        _request = request;
        Busy = true;
        Status = "Reading effective settings…";
        try
        {
            var report = await _read(endpoint, project, folder, request.Token);
            if (ReferenceEquals(_request, request))
            {
                Show(report);
            }
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            if (ReferenceEquals(_request, request))
            {
                Status = exception is OperationCanceledException
                    ? "Request cancelled. Refresh to retry."
                    : $"Settings unavailable: {exception.Message}\nCheck the connection and choose Refresh to retry.";
            }
        }
        finally
        {
            if (ReferenceEquals(_request, request))
            {
                _request = null;
                Busy = false;
            }
        }
    }

    /// <summary>Checks for expected transport errors.</summary>
    /// <param name="exception">The failure.</param>
    /// <returns>Whether the request failed to complete.</returns>
    private static bool IsUnavailable(Exception exception) => exception is IOException or InvalidOperationException or System.Net.Http.HttpRequestException or OperationCanceledException;

    /// <summary>Captures host folder mappings without relying on host names being unique.</summary>
    /// <param name="main">The current desktop.</param>
    /// <returns>Display labels mapped to project folders.</returns>
    private static Dictionary<string, string> Folders(MainViewModel main)
    {
        var folders = new Dictionary<string, string>();
        foreach (var host in main.Hosts)
        {
            folders.Add($"{host.Name} · {host.Saved.Id.ToString("N")[..HostPrefixLength]}", main.Projects.Selected.Info.FindFolder(host.Saved.Id));
        }

        return folders;
    }

    /// <summary>Signals cancellation while the reading operation owns disposal.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private void CancelRequest() => _request?.Cancel();

    /// <summary>Validates the selected host and project scope.</summary>
    /// <param name="endpoint">The current pinned endpoint.</param>
    /// <param name="project">The project identity or machine scope.</param>
    /// <param name="folder">The project folder on this host.</param>
    /// <returns>Whether a request can be sent.</returns>
    private bool TryScope(out NodeEndpoint endpoint, out Guid project, out string folder)
    {
        endpoint = null!;
        project = Machine ? Guid.Empty : _project.Id;
        folder = string.Empty;
        if (Host is not { } host)
        {
            Status = "Choose a host to read its effective settings.";
            return false;
        }

        if (!_online().TryGetValue(host, out endpoint!))
        {
            Status = "This host is offline. Reconnect it and refresh, or choose another host.";
            return false;
        }

        if (Machine)
        {
            return true;
        }

        if (project == Guid.Empty || !_folders.TryGetValue(host, out folder!) || folder.Length == 0)
        {
            Status = "This project has no folder on the selected host. Choose machine scope or another host.";
            return false;
        }

        return true;
    }

    /// <summary>Displays the returned values and all reported source diagnostics.</summary>
    /// <param name="report">The host's report.</param>
    private void Show(ManagedReport report)
    {
        Status = report.Status;
        foreach (var source in report.Sources)
        {
            Sources.Add(source);
        }

        if (!report.Success)
        {
            return;
        }

        foreach (var setting in report.Settings)
        {
            Settings.Add(setting);
        }
    }
}
