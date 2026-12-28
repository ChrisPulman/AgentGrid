// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Mcp;

namespace AgentGrid.App.ViewModels;

/// <summary>Reviews the access granted to external assistants in this Master session.</summary>
/// <param name="access">Master consent and audit owner.</param>
internal sealed class McpAccessViewModel(McpAccess access) : ViewModel
{
    /// <summary>The scope last reviewed by the operator.</summary>
    private string _reviewedScope = string.Empty;

    /// <summary>The conversation last offered for inspection.</summary>
    private string _reviewedTask = string.Empty;

    /// <summary>Identifies the exact project and agent behind the displayed names.</summary>
    private (Guid Project, AgentGrid.Core.Contracts.NodeProfile? Leader) _reviewedTarget;

    /// <summary>Gets the active client grants.</summary>
    public McpClientInfo[] Clients { get; private set; } = [];

    /// <summary>Gets the audit entries in newest-first order.</summary>
    public McpAuditItem[] Audit { get; private set; } = [];

    /// <summary>Gets the currently selected project and orchestrator.</summary>
    public string Scope => access.Scope;

    /// <summary>Gets whether this session has an eligible project target.</summary>
    public bool HasTarget => access.Target.Project != Guid.Empty;

    /// <summary>Gets the selected conversation available for explicit sharing.</summary>
    public string SelectedTask => access.SelectedTask;

    /// <summary>Gets whether a selected conversation can be shared.</summary>
    public bool HasSelectedTask => SelectedTask.Length > 0;

    /// <summary>Gets whether the Master has no active client grants.</summary>
    public bool IsEmpty => Clients.Length == 0;

    /// <summary>Gets whether audit entries are available.</summary>
    public bool HasAudit => Audit.Length > 0;

    /// <summary>Gets or sets the assistant's recognizable name.</summary>
    public string Name { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets whether the client may launch tasks.</summary>
    public bool Launch { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); }

    /// <summary>Gets or sets whether the client may message its own tasks.</summary>
    public bool MessageTasks { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); }

    /// <summary>Gets or sets whether the client may inspect allowed task events.</summary>
    public bool Events { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); } = true;

    /// <summary>Gets or sets whether the selected conversation is shared for inspection.</summary>
    public bool IncludeSelected { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); }

    /// <summary>Gets or sets whether the operator has reviewed the session scope.</summary>
    public bool Consent { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); }

    /// <summary>Gets or sets the selected active client.</summary>
    public McpClientInfo? SelectedClient
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(CanRevoke));
            }
        }
    }

    /// <summary>Gets whether a client is selected for revocation.</summary>
    public bool CanRevoke => SelectedClient is not null;

    /// <summary>Gets the single presentation of newly generated connection configuration.</summary>
    public string Configuration { get; private set; } = string.Empty;

    /// <summary>Gets whether newly generated configuration is visible.</summary>
    public bool HasConfiguration => Configuration.Length > 0;

    /// <summary>Gets the latest action feedback.</summary>
    public string Status { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); } = string.Empty;

    /// <summary>Refreshes public snapshots while preserving the selected client.</summary>
    internal void Refresh()
    {
        var target = access.Target;
        if (_reviewedScope != Scope || _reviewedTask != SelectedTask || _reviewedTarget != target)
        {
            _reviewedTarget = target;
            Consent = false;
            IncludeSelected = false;
            _reviewedScope = Scope;
            _reviewedTask = SelectedTask;
        }

        var id = SelectedClient?.Id;
        Clients = access.Clients;
        Audit = Array.ConvertAll(access.Audit, McpAuditItem.From);
        SelectedClient = Array.Find(Clients, client => client.Id == id);
        Raise(nameof(Clients));
        Raise(nameof(Audit));
        Raise(nameof(Scope));
        Raise(nameof(HasTarget));
        Raise(nameof(SelectedTask));
        Raise(nameof(HasSelectedTask));
        Raise(nameof(IsEmpty));
        Raise(nameof(HasAudit));
    }

    /// <summary>Applies a read-only preset before consent is reviewed.</summary>
    internal void UseReadOnly()
    {
        Launch = false;
        MessageTasks = false;
        Events = true;
        Consent = false;
        Status = "Read-only access selected. Review the project and conversation before granting access.";
    }

    /// <summary>Creates one explicit, session-only grant.</summary>
    internal void Grant()
    {
        Refresh();
        if (!Consent)
        {
            Status = "Review the scope and confirm session access before creating a client.";
            return;
        }

        Execute(() =>
        {
            SetConfiguration(access.Grant(Name.Trim(), Launch, MessageTasks, Events, Events && HasSelectedTask && IncludeSelected));
            Consent = false;
            Name = string.Empty;
            Status = "Client access granted for this Master session. Copy the configuration now, then hide it.";
        });
    }

    /// <summary>Revokes the selected client's grant.</summary>
    internal void Revoke()
    {
        if (SelectedClient is not { } selected)
        {
            return;
        }

        Execute(() =>
        {
            access.Revoke(selected.Id);
            ClearConfiguration();
            Status = "Client access revoked.";
        });
    }

    /// <summary>Discards the only displayed copy of a client credential.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ClearConfiguration()
    {
        if (!HasConfiguration)
        {
            return;
        }

        SetConfiguration(string.Empty);
        Status = "Configuration hidden. Revoke access when this client is finished.";
    }

    /// <summary>Reports clipboard completion without reproducing the configuration.</summary>
    /// <param name="copied">Whether a clipboard was available.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ReportCopy(bool copied) => Status = copied
        ? "Configuration copied. Store it in the intended assistant's MCP settings."
        : "Clipboard unavailable. Select the configuration to copy it.";

    /// <summary>Updates the short-lived credential presentation.</summary>
    /// <param name="configuration">Fresh configuration or an empty string.</param>
    private void SetConfiguration(string configuration)
    {
        Configuration = configuration;
        Raise(nameof(Configuration));
        Raise(nameof(HasConfiguration));
    }

    /// <summary>Applies an operation and reports a recoverable configuration failure.</summary>
    /// <param name="action">Consent operation.</param>
    private void Execute(Action action)
    {
        try
        {
            action();
            Refresh();
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            Status = error.Message;
        }
    }
}
