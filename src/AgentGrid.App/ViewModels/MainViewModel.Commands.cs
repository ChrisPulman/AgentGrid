// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Resolves reviewed provider commands on the selected installation.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Refreshes provider suggestions only when the prompt changes.</summary>
    /// <param name="sender">Composer.</param>
    /// <param name="args">Property change.</param>
    private void OnCommandDraft(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Composer.Prompt))
        {
            ProviderCommands.Refresh();
        }
    }

    /// <summary>Identifies the same provider as the send action.</summary>
    /// <returns>The command destination or null.</returns>
    private NodeViewModel? CommandOwner()
    {
        var line = ComposerLine(FindContinued(), out _);
        return line.Length > 0 ? _line.FindNode(line[0]) : null;
    }

    /// <summary>Checks command requirements before any files are sent.</summary>
    /// <param name="line">Eligible leaders, restricted to the selected provider for commands.</param>
    /// <param name="thread">Current conversation.</param>
    /// <returns>The selected command name.</returns>
    /// <exception cref="InvalidOperationException">The command does not accept the current draft.</exception>
    private string ResolveCommand(ref AgentGrid.Core.Contracts.NodeProfile[] line, ThreadViewModel? thread)
    {
        var leader = line[0];
        var command = ProviderCommands.Resolve(leader);
        if (command.Length > 0)
        {
            line = [leader];
        }

        if (command != "compact" || _line.FindNode(leader)?.Agent.Kind != AgentGrid.Core.Contracts.AgentKind.Codex)
        {
            return command;
        }

        ValidateCompaction(leader, thread);
        return command;
    }

    /// <summary>Checks the command is bound to a specific session before uploading files.</summary>
    /// <param name="leader">Selected provider.</param>
    /// <param name="thread">Conversation being continued.</param>
    /// <exception cref="InvalidOperationException">Compaction cannot be applied to this draft.</exception>
    private void ValidateCompaction(AgentGrid.Core.Contracts.NodeProfile leader, ThreadViewModel? thread)
    {
        var same = _line.HasLed(leader, thread, NextAccount is not null);
        if (!same || thread?.Session.Length is not > 0)
        {
            throw new InvalidOperationException("Open a completed conversation with this Codex account before using /compact.");
        }

        if (Composer.GetPrompt() != "/compact" || Composer.HasAttachments || Composer.IsGoal)
        {
            throw new InvalidOperationException("Use /compact alone without arguments, attachments or a goal. Your draft is preserved.");
        }
    }

    /// <summary>Prevents a native command being reinterpreted as a steering or queued message.</summary>
    /// <returns>Whether this message must wait for an idle turn.</returns>
    private bool RejectActiveCommand()
    {
        if (!ProviderCommands.IsCommand)
        {
            return false;
        }

        Error = "Provider commands need an idle conversation. Wait for this turn or choose ordinary text.";
        return true;
    }
}
