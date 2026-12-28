// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services.Mcp;

/// <summary>Owns ephemeral, explicitly approved client grants on the Master dispatcher.</summary>
/// <param name="main">The granting desktop.</param>
/// <param name="folder">Private profile folder.</param>
/// <param name="clock">Audit timestamps.</param>
internal sealed partial class McpAccess(MainViewModel main, string folder, TimeProvider clock) : IDisposable
{
    /// <summary>Task creation permission.</summary>
    internal const string Launch = "tasks_launch";

    /// <summary>Task steering permission.</summary>
    internal const string Message = "tasks_message";

    /// <summary>Event inspection permission.</summary>
    internal const string Events = "tasks_events";

    /// <summary>Project inspection permission.</summary>
    private const string Discover = "projects_list";

    /// <summary>Private endpoint discovery for the stdio bridge.</summary>
    private const string Capabilities = "capabilities";

    /// <summary>Active grants keyed by a public revocation identifier.</summary>
    private readonly Dictionary<Guid, McpGrant> _grants = [];

    /// <summary>Random endpoint for this Master session.</summary>
    private readonly string _pipe = Guid.NewGuid().ToString("N");

    /// <summary>Private audit journal.</summary>
    private readonly string _path = Path.Combine(folder, "mcp-audit.log");

    /// <summary>Listener started only after consent.</summary>
    private McpPipeServer? _server;

    /// <summary>Whether the Master has shut down.</summary>
    private bool _disposed;

    /// <summary>Notifies the consent window.</summary>
    internal event EventHandler? Changed;

    /// <summary>Gets the selected project and provider identity for consent revalidation.</summary>
    internal (Guid Project, AgentGrid.Core.Contracts.NodeProfile? Leader) Target =>
        main.McpTarget() is { } target ? (target.Project.Id, target.Leader) : default;

    /// <summary>Gets the exact proposed target.</summary>
    internal string Scope => main.McpTarget() is { } target
        ? $"{target.Project.Name} · {target.Leader.Name} · {target.Project.FindFolder(target.Leader.HostId)}"
        : "Select a project with a connected orchestrator and working folder.";

    /// <summary>Gets the optional conversation, distinguished even when titles repeat.</summary>
    internal string SelectedTask => main.McpSelected() is { } task ? $"{task.Title} · {task.TaskId:N}" : string.Empty;

    /// <summary>Gets current public entries.</summary>
    internal McpClientInfo[] Clients
    {
        get
        {
            List<McpClientInfo> clients = [];
            foreach (var grant in _grants.Values)
            {
                clients.Add(grant.Info);
            }

            return [.. clients];
        }
    }

    /// <summary>Gets recent sanitized audit records.</summary>
    internal string[] Audit { get; private set; } = LoadAudit(folder);

    /// <inheritdoc/>
    public void Dispose()
    {
        _disposed = true;
        _grants.Clear();
        _server?.Dispose();
        _server = null;
    }

    /// <summary>Creates an in-memory capability, returning the secret only once.</summary>
    /// <param name="name">Client label.</param>
    /// <param name="launch">Permit new read-only runs.</param>
    /// <param name="message">Permit messages to own tasks.</param>
    /// <param name="events">Permit public event snapshots.</param>
    /// <param name="includeSelected">Share the selected task for observation only.</param>
    /// <returns>A stdio configuration fragment.</returns>
    /// <exception cref="InvalidOperationException">No eligible scope or conflicting consent.</exception>
    internal string Grant(string name, bool launch, bool message, bool events, bool includeSelected)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateName(name);
        var target = main.McpTarget() ?? throw new InvalidOperationException("Select a connected project and orchestrator.");
        var tools = Permissions(launch, message, events);
        var shared = includeSelected && events ? main.McpSelected()?.TaskId ?? throw new InvalidOperationException("Select a task in this project.") : Guid.Empty;
        var info = new McpClientInfo(Guid.NewGuid(), name, Scope, string.Join("  /  ", Array.ConvertAll(tools, McpAuditItem.Permission)));
        var secret = Secrets.CreateToken();
        var grant = new McpGrant(info, Secrets.Hash(secret), target.Project, target.Leader, tools, shared);
        _server ??= new(_pipe, DispatchAsync);
        _server.Start();
        Record(grant, $"Granted {info.Permissions}", shared);
        _grants.Add(info.Id, grant);
        Changed?.Invoke(this, EventArgs.Empty);
        const string config = """
            {"mcpServers":{"agentgrid":{"command":"agentgrid-node","args":["mcp"],"env":{"AGENTGRID_MCP_PIPE":"PIPE_NAME","AGENTGRID_MCP_TOKEN":"TOKEN_VALUE"}}}}
            """;
        return config.Replace("PIPE_NAME", _pipe, StringComparison.Ordinal).Replace("TOKEN_VALUE", secret, StringComparison.Ordinal);
    }

    /// <summary>Immediately invalidates a capability, even if the journal is unavailable.</summary>
    /// <param name="id">Public grant identifier.</param>
    internal void Revoke(Guid id)
    {
        if (!_grants.Remove(id, out var grant))
        {
            return;
        }

        if (_grants.Count == 0)
        {
            _server?.Dispose();
            _server = null;
        }

        Record(grant, "Revoked", default);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Determines which actions the client may discover and invoke.</summary>
    /// <param name="launch">New tasks.</param>
    /// <param name="message">Owned tasks.</param>
    /// <param name="events">Shared task events.</param>
    /// <returns>Approved tools.</returns>
    /// <exception cref="InvalidOperationException">A messaging client cannot own tasks.</exception>
    private static string[] Permissions(bool launch, bool message, bool events)
    {
        if (message && !launch)
        {
            throw new InvalidOperationException("Messaging is limited to tasks this client launches. Enable launch or disable messaging.");
        }

        List<string> tools = [Discover];
        if (launch)
        {
            tools.Add(Launch);
        }

        if (message)
        {
            tools.Add(Message);
        }

        if (events)
        {
            tools.Add(Events);
        }

        return [.. tools];
    }

    /// <summary>Reads previous audit entries without recovering any permission.</summary>
    /// <param name="root">Private profile.</param>
    /// <returns>Newest entries first.</returns>
    private static string[] LoadAudit(string root)
    {
        var file = Path.Combine(root, "mcp-audit.log");
        try
        {
            return File.Exists(file) ? File.ReadAllLines(file) : [];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return ["Previous MCP audit records are unavailable."];
        }
    }

    /// <summary>Requires a distinct single-line label.</summary>
    /// <param name="name">Proposed label.</param>
    /// <exception cref="InvalidOperationException">Invalid label.</exception>
    private void ValidateName(string name)
    {
        const int maxClients = 32;
        const int maxName = 60;
        if (string.IsNullOrWhiteSpace(name) || name.Length > maxName || _grants.Count >= maxClients
            || Array.Exists(Clients, item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Use a unique client name up to 60 characters. A session supports 32 clients.");
        }

        foreach (var character in name)
        {
            if (!char.IsLetterOrDigit(character) && !" -_.".Contains(character))
            {
                throw new InvalidOperationException("Use letters, numbers, spaces, dots, underscores or dashes.");
            }
        }
    }

    /// <summary>Persists bounded metadata only, without tokens, prompts or answers.</summary>
    /// <param name="grant">Recognized client.</param>
    /// <param name="action">Trusted action label.</param>
    /// <param name="target">Target task.</param>
    private void Record(McpGrant? grant, string action, Guid target)
    {
        const int retained = 299;
        var task = target == Guid.Empty || grant?.Project.Id == target ? string.Empty : $" · Task {target:N}";
        var line = $"{clock.GetUtcNow():u} · {grant?.Info.Name ?? "Unknown client"} · {action} · Client {grant?.Info.Id:N} · Project {grant?.Project.Id:N}{task}";
        string[] next = [line, .. Audit.AsSpan(0, Math.Min(retained, Audit.Length))];
        PrivateFile.Write(_path, Encoding.UTF8.GetBytes(string.Join('\n', next)));
        Audit = next;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
