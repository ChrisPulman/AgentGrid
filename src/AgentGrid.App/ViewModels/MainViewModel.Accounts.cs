// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Accounts;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;

namespace AgentGrid.App.ViewModels;

/// <summary>Scopes explicit account choices to a single manual submission without mutating the ranked grid.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Workspace reviewed when the one-shot account was chosen.</summary>
    private Guid _accountProject;

    /// <summary>Conversation whose history may be shared with the chosen provider.</summary>
    private Guid _accountConversation;

    /// <summary>Gets the configured orchestrators, including unavailable accounts for diagnostics.</summary>
    public NodeViewModel[] AccountChoices => [.. Orchestrators];

    /// <summary>Gets the named profiles without exposing the stored array.</summary>
    public AccountPreset[] AccountOptions => Array.FindAll(_settings.AccountPresets ?? [], static item => item is { Label.Length: > 0, InstallationId.Length: > 0, Model: not null, Effort: not null });

    /// <summary>Gets the explicitly selected destination for one manual submission.</summary>
    public AccountPreset? NextAccount { get; private set => Set(ref field, value); }

    /// <summary>Gets the owner of the selected conversation independent of the next destination.</summary>
    public string AccountOwner
    {
        get
        {
            if (Selected?.Leader is { } owner)
            {
                var host = FindHost(owner.HostId)?.Name ?? "disconnected host";
                return $"Session · {owner.Name} on {host}";
            }

            return Selected is null ? "New task · ranked orchestrators" : $"Session · {Selected.Main.Node}";
        }
    }

    /// <summary>Gets the reviewed route or the default routing explanation.</summary>
    public string AccountRoute => NextAccount is { } account ? $"Next send · {account.Label}" : "Accounts";

    /// <summary>Arms a single approved account for the next idle send.</summary>
    /// <param name="preset">Chosen profile, or null for ranked selection.</param>
    /// <returns>Safe validation feedback.</returns>
    internal string SetAccount(AccountPreset? preset)
    {
        if (IsSending)
        {
            return "Wait for the current submission to finish.";
        }

        if (preset is not null && CheckAccount(preset, out _) is { Length: > 0 } problem)
        {
            return problem;
        }

        _accountProject = Projects.Selected.Info.Id;
        _accountConversation = FindContinued()?.TaskId ?? Guid.Empty;
        NextAccount = preset;
        Raise(nameof(AccountRoute));
        ProviderCommands.Refresh();
        return string.Empty;
    }

    /// <summary>Writes or replaces a named model preset without dispatching it.</summary>
    /// <param name="preset">Proposed profile.</param>
    /// <returns>Validation feedback.</returns>
    internal string SaveAccount(AccountPreset preset)
    {
        var problem = CheckAccount(preset, out _);
        if (problem.Length > 0)
        {
            return problem;
        }

        var remaining = Array.FindAll(AccountOptions, item => !string.Equals(item.Label, preset.Label, StringComparison.OrdinalIgnoreCase));
        Change(known => known with { AccountPresets = [.. remaining, preset] });
        Raise(nameof(AccountOptions));
        return string.Empty;
    }

    /// <summary>Forgets only the named choice, leaving the host account and its task intact.</summary>
    /// <param name="preset">Profile selected for removal.</param>
    /// <returns>Any validation feedback.</returns>
    internal string RemoveAccount(AccountPreset preset)
    {
        if (IsSending)
        {
            return "Wait for the current submission to finish.";
        }

        Change(known => known with { AccountPresets = Array.FindAll(AccountOptions, item => item != preset) });
        Raise(nameof(AccountOptions));
        return NextAccount == preset ? SetAccount(null) : string.Empty;
    }

    /// <summary>Clears the one-shot route only after the host accepts the submission.</summary>
    private void ConsumeAccount()
    {
        NextAccount = null;
        Raise(nameof(AccountRoute));
        Raise(nameof(AccountOwner));
    }

    /// <summary>Checks the host, provider capability and project immediately before use.</summary>
    /// <param name="preset">The selected profile.</param>
    /// <param name="node">The current orchestrator, when present.</param>
    /// <returns>Actionable feedback.</returns>
    private string CheckAccount(AccountPreset preset, out NodeViewModel? node)
    {
        const int maximumLabel = 80;
        node = Array.Find(AccountChoices, candidate => candidate.HostId == preset.HostId && candidate.InstallationId == preset.InstallationId);
        if (node is null)
        {
            return "The selected account is no longer an orchestrator. Review Accounts before sending.";
        }

        if (preset.Label is null || preset.Label.Length > maximumLabel || DraftSecrets.Contains(preset.Label))
        {
            return "Use a short account label without credentials.";
        }

        var project = Projects.Selected;
        return !project.IsNone && project.Info.FindFolder(node.HostId).Length == 0
            ? "Add a project folder on the selected host before using this account."
            : AccountPresets.Validate(preset, node);
    }

    /// <summary>Resolves the manual route without changing scheduled tasks or queued work.</summary>
    /// <param name="thread">Conversation being continued.</param>
    /// <param name="problem">The reason no route is available.</param>
    /// <returns>Only the selected installation for an explicit choice.</returns>
    private NodeProfile[] ComposerLine(ThreadViewModel? thread, out string problem)
    {
        var project = Projects.Selected;
        if (NextAccount is not { } account)
        {
            var profiles = _line.Keep(_line.List(project), thread);
            problem = profiles.Length == 0 ? _line.DescribeAbsence(project) : string.Empty;
            return profiles;
        }

        if (_accountProject != project.Info.Id || _accountConversation != (thread?.TaskId ?? Guid.Empty))
        {
            problem = "The conversation or workspace changed. Review Accounts before sending.";
            return [];
        }

        problem = CheckAccount(account, out var node);
        return problem.Length == 0 ? [AccountPresets.WithPreset(account, node!)] : [];
    }

    /// <summary>Rechecks the selected route after asynchronous attachment processing.</summary>
    /// <param name="account">Original approval.</param>
    /// <param name="project">Original project.</param>
    /// <param name="thread">Original conversation.</param>
    /// <param name="leader">Submitted account settings.</param>
    /// <returns>Whether the exact reviewed destination remains available.</returns>
    private bool AccountStillValid(AccountPreset? account, ProjectViewModel project, ThreadViewModel? thread, NodeProfile leader)
    {
        if (account is null)
        {
            return true;
        }

        var line = ComposerLine(FindContinued(), out var problem);
        if (NextAccount == account && Projects.Selected == project && thread == FindContinued() && thread is not { IsActive: true } && line is [var selected] && selected == leader)
        {
            return true;
        }

        Error = problem.Length > 0 ? problem : "The selected session or account changed. Review Accounts and send again.";
        return false;
    }
}
