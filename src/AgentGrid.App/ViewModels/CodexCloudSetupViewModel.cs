// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Settings;

namespace AgentGrid.App.ViewModels;

/// <summary>Registers a hosted job provider on this computer without allocating a remote machine.</summary>
/// <param name="store">The local node store.</param>
/// <param name="reload">Reloads the local profile list.</param>
internal sealed class CodexCloudSetupViewModel(NodeStore store, Action reload) : ViewModel
{
    /// <summary>Default name for an additional job node.</summary>
    private const string DefaultName = "Codex Cloud";

    /// <summary>Gets or sets the node name displayed in the grid.</summary>
    public string Name { get; set => Set(ref field, value); } = DefaultName;

    /// <summary>Gets or sets the saved environment identifier.</summary>
    public string Identifier { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets whether the operator permits the hosted job to edit the project.</summary>
    public bool AllowEdits { get; set => Set(ref field, value); }

    /// <summary>Gets the result of the latest explicit save.</summary>
    public string Message { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the initial worker policy on the Master before discovery completes.</summary>
    internal Action<NodeSetup>? Register { get; set; }

    /// <summary>Adds one hosted profile while preserving local agents and their sign-in configuration.</summary>
    internal void Add()
    {
        var id = Identifier.Trim();
        var name = Name.Trim();
        if (!LooksLikeId(id))
        {
            Message = "Paste the environment ID from Codex, including the part before ~ if present. A display name or API key will not work.";
            return;
        }

        try
        {
            var settings = store.LoadSettings();
            if (Array.Find(settings.Agents, agent => agent.Kind == AgentKind.Codex && agent.Cloud == id) is { } existing)
            {
                Message = $"This environment is already configured as {existing.Name}. Check its status in Nodes.";
                return;
            }

            var updated = SettingsEditor.AddAgent(settings, AgentKind.Codex, name, [$"cloud={id}"]);
            var profile = SettingsEditor.ListAgents(updated).Find(agent => agent.Name == name && agent.Cloud == id)!;
            var access = AllowEdits ? PermissionLevel.AutoEdit : PermissionLevel.ReadOnly;
            if (access > settings.Limits.MaxPermission)
            {
                Message = "This computer does not allow AutoEdit. Clear the edit option to add a read-only node.";
                return;
            }

            store.SaveSettings(updated);
            Register?.Invoke(new(settings.Id, profile.Id, string.Empty, string.Empty, access, string.Empty, string.Empty, IsWorker: true, Rank: 0));
            Identifier = string.Empty;
            Name = DefaultName;
            AllowEdits = false;
            Message = $"Saved {name} with {access} access. Check Nodes for readiness. The first job verifies access to the environment.";
            reload();
        }
        catch (InvalidOperationException error)
        {
            Message = error.Message;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Message = "Could not read or save local profiles. Check the node folder permissions and retry.";
        }
    }

    /// <summary>Rejects display names, shell input and credentials before saving a profile.</summary>
    /// <param name="value">The trimmed environment ID.</param>
    /// <returns>Whether this is a recognizable provider identifier.</returns>
    private static bool LooksLikeId(string value)
    {
        var suffix = value[(value.LastIndexOf('~') + 1)..];
        return Guid.TryParseExact(value, "D", out _)
            || (suffix.StartsWith("asenvcfg_", StringComparison.Ordinal) && suffix.Length > "asenvcfg_".Length)
            || (value.StartsWith("env_", StringComparison.Ordinal) && value.Length > "env_".Length);
    }
}
