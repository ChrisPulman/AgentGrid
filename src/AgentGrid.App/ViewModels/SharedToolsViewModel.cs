// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Text;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.SharedTools;

namespace AgentGrid.App.ViewModels;

/// <summary>Reviews project tools on one explicitly selected, pinned host.</summary>
internal sealed class SharedToolsViewModel : ViewModel, IDisposable
{
    /// <summary>The length of the displayed host identifier.</summary>
    private const int HostPrefixLength = 8;

    /// <summary>The protocol action that updates an entry.</summary>
    private const string UpdateOperation = "update";

    /// <summary>The protocol action that removes an entry.</summary>
    private const string RemoveOperation = "remove";

    /// <summary>The protocol action that restores an entry.</summary>
    private const string RollbackOperation = "rollback";

    /// <summary>The protocol action that reads entries.</summary>
    private const string ListOperation = "list";

    /// <summary>The fixed project scope.</summary>
    private readonly ProjectInfo _project;

    /// <summary>The pinned online connections.</summary>
    private readonly Dictionary<string, NodeEndpoint> _endpoints;

    /// <summary>The installed providers for each connection.</summary>
    private readonly Dictionary<string, AgentInstallation[]> _providers = [];

    /// <summary>Cancels requests when the window closes.</summary>
    private readonly CancellationTokenSource _lifetime = new();

    /// <summary>The latest stored snapshot.</summary>
    private SharedTool[] _items = [];

    /// <summary>Initializes a new instance of the <see cref="SharedToolsViewModel"/> class.</summary>
    /// <param name="main">The master whose selected project is captured.</param>
    internal SharedToolsViewModel(MainViewModel main)
    {
        _project = main.Projects.Selected.Info;
        _endpoints = main.OnlineNodes();
        foreach (var entry in _endpoints)
        {
            Hosts.Add(entry.Key);
            foreach (var host in main.Hosts)
            {
                if (entry.Key != $"{host.Name} · {host.Saved.Id.ToString("N")[..HostPrefixLength]}")
                {
                    continue;
                }

                var agents = new List<AgentInstallation>();
                foreach (var node in host.Nodes)
                {
                    agents.Add(node.Agent);
                }

                _providers.Add(entry.Key, [.. agents]);
            }
        }

        Status = _project.Id == Guid.Empty ? "Select a project before managing its tools." : "Choose a host, then refresh its project tools.";
    }

    /// <summary>Gets the project name fixed for this window.</summary>
    public string ProjectName => _project.Name;

    /// <summary>Gets the available host labels.</summary>
    public ObservableCollection<string> Hosts { get; } = [];

    /// <summary>Gets the installed shared entries.</summary>
    public ObservableCollection<SharedTool> Items { get; } = [];

    /// <summary>Gets or sets the explicit management host, separate from task routing.</summary>
    public string? Host
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            _items = [];
            Items.Clear();
            Selected = null;
            Compatibility = string.Empty;
            Status = "Refresh to read project tools from this host.";
            Raise(nameof(CanManage));
        }
    }

    /// <summary>Gets or sets the stored item whose revision protects changes.</summary>
    public SharedTool? Selected
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            PopulateEditor(value);
            Raise(nameof(HasSelection));
        }
    }

    /// <summary>Gets or sets the entry name.</summary>
    public string Name { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the version label.</summary>
    public string Version { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the MCP HTTP endpoint.</summary>
    public string Url { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets only the node environment variable name.</summary>
    public string Credential { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets skill Markdown instead of an MCP endpoint.</summary>
    public string Skill { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the latest node response or validation message.</summary>
    public string Status { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets every installed provider's effective names and collision report.</summary>
    public string Compatibility { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether a request is underway.</summary>
    public bool Busy
    {
        get;
        private set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(CanManage));
            Raise(nameof(HasSelection));
        }
    }

    /// <summary>Gets whether the fixed scope and chosen host permit a request.</summary>
    public bool CanManage => !Busy && _project.Id != Guid.Empty && Host is not null;

    /// <summary>Gets whether revision-protected actions are available.</summary>
    public bool HasSelection => CanManage && Selected is not null;

    /// <inheritdoc/>
    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    /// <summary>Clears the editor for a new tool.</summary>
    internal void New()
    {
        Selected = null;
        PopulateEditor(null);
    }

    /// <summary>Sends a reviewed action to the pinned host and preserves its status.</summary>
    /// <param name="operation">The requested registry action.</param>
    /// <returns>The completion of the request.</returns>
    internal async Task SendAsync(string operation)
    {
        if (!CanManage || Host is not { } host || !_endpoints.TryGetValue(host, out var endpoint))
        {
            return;
        }

        var request = Prepare(operation);
        if (request is null)
        {
            return;
        }

        var token = _lifetime.Token;
        Busy = true;
        try
        {
            var reply = await SharedToolClient.SendAsync(endpoint, request, token);
            DisplayReply(operation, reply, host);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or System.Net.Http.HttpRequestException or OperationCanceledException)
        {
            Status = exception is OperationCanceledException ? "Request cancelled." : exception.Message;
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Creates the empty metadata used for list requests.</summary>
    /// <returns>An empty entry.</returns>
    private static SharedTool EmptyItem() => new(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, [], Guid.Empty);

    /// <summary>Checks whether an action requires an installed revision.</summary>
    /// <param name="operation">The registry action.</param>
    /// <returns>Whether a stored entry is required.</returns>
    private static bool RequiresSelection(string operation) => operation is UpdateOperation or RemoveOperation or RollbackOperation;

    /// <summary>Checks an optional MCP URL.</summary>
    /// <param name="url">The endpoint text.</param>
    /// <returns>Whether it is empty or an approved transport.</returns>
    private static bool ValidUrl(string url)
    {
        if (url.Length == 0)
        {
            return true;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0)
        {
            return false;
        }

        return uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);
    }

    /// <summary>Checks an optional environment variable name.</summary>
    /// <param name="credential">The environment variable name.</param>
    /// <returns>Whether the name is safe to send as metadata.</returns>
    private static bool ValidCredential(string credential)
    {
        const string prefix = "AGENTGRID_MCP_";
        if (credential.Length == 0)
        {
            return true;
        }

        if (!credential.StartsWith(prefix, StringComparison.Ordinal) || credential.Length == prefix.Length)
        {
            return false;
        }

        foreach (var character in credential)
        {
            if (!(char.IsAsciiLetterOrDigit(character) || character == '_'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Loads a stored entry into the editor.</summary>
    /// <param name="value">The entry, or null for a blank editor.</param>
    private void PopulateEditor(SharedTool? value)
    {
        var entry = value ?? EmptyItem();
        Name = entry.Name;
        Version = entry.Version;
        Url = entry.Url;
        Credential = entry.Credential;
        Skill = entry.Skill;
    }

    /// <summary>Builds the reviewed protocol request.</summary>
    /// <param name="operation">The registry action.</param>
    /// <returns>The validated request, or null.</returns>
    private SharedToolRequest? Prepare(string operation)
    {
        var original = Selected;
        if (RequiresSelection(operation) && original is null)
        {
            Status = "Select an installed entry first.";
            return null;
        }

        var item = new SharedTool(Name.Trim(), Version.Trim(), Url.Trim(), Credential.Trim(), Skill, [], Guid.Empty);
        if (operation is "test" or "install" or UpdateOperation && !Validate(item))
        {
            return null;
        }

        item = operation switch
        {
            ListOperation => EmptyItem(),
            RemoveOperation or RollbackOperation => original!,
            _ => item,
        };
        return new(_project.Id, operation, item, RequiresSelection(operation) ? original!.Revision : Guid.Empty);
    }

    /// <summary>Displays test discovery or the host's committed snapshot.</summary>
    /// <param name="operation">The completed action.</param>
    /// <param name="reply">The node response.</param>
    /// <param name="host">The pinned host label.</param>
    private void DisplayReply(string operation, SharedToolReply reply, string host)
    {
        Status = reply.Status;
        if (!reply.Success)
        {
            return;
        }

        if (operation == "test")
        {
            if (reply.Items is [{ Tools.Length: > 0 } candidate])
            {
                Status = $"Discovered tools: {string.Join(", ", candidate.Tools)}. No changes saved.";
            }

            return;
        }

        Show(reply.Items, host);
        Status = operation switch
        {
            "install" => "Installed. New runs on this host will use the entry.",
            UpdateOperation => "Updated. New runs on this host will use the new version.",
            RollbackOperation => "Restored the previous version for new runs.",
            RemoveOperation => "Removed the entry and its rollback history.",
            _ => reply.Status,
        };
    }

    /// <summary>Validates public metadata without reading any environment secret.</summary>
    /// <param name="item">The reviewed candidate.</param>
    /// <returns>Whether the candidate can be sent.</returns>
    private bool Validate(SharedTool item)
    {
        if (item.Name.Length == 0 || item.Version.Length == 0)
        {
            Status = "Enter a name and version.";
            return false;
        }

        if (!ValidateKind(item))
        {
            return false;
        }

        if (!ValidUrl(item.Url))
        {
            Status = "Use HTTPS or a loopback HTTP endpoint without embedded credentials.";
            return false;
        }

        if (ValidCredential(item.Credential))
        {
            return true;
        }

        Status = "Use only an AGENTGRID_MCP_* environment variable name. Never enter a secret.";
        return false;
    }

    /// <summary>Ensures skill Markdown and MCP configuration are exclusive.</summary>
    /// <param name="item">The candidate metadata.</param>
    /// <returns>Whether exactly one entry kind is configured.</returns>
    private bool ValidateKind(SharedTool item)
    {
        var hasSkill = item.Skill.Length > 0;
        if (hasSkill == (item.Url.Length > 0) || (hasSkill && item.Credential.Length > 0))
        {
            Status = "Provide either skill Markdown or an MCP endpoint. Credentials apply only to MCP.";
            return false;
        }

        return true;
    }

    /// <summary>Displays stored entries and compatibility for every installed provider.</summary>
    /// <param name="items">The node's stored entries.</param>
    /// <param name="host">The pinned host label.</param>
    private void Show(SharedTool[] items, string host)
    {
        _items = items;
        Items.Clear();
        foreach (var item in _items)
        {
            Items.Add(item);
        }

        Selected = null;
        var report = new StringBuilder();
        if (_providers.TryGetValue(host, out var agents))
        {
            foreach (var agent in agents)
            {
                _ = report.AppendLine($"{agent.Name} {agent.Version}");
                _ = report.AppendLine(SharedCompatibility.Describe(agent, _items));
                _ = report.AppendLine();
            }
        }

        Compatibility = report.Length > 0 ? report.ToString() : "No installed providers were reported by this host.";
    }
}
