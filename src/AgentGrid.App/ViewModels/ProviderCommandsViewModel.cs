// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Previews commands from the selected provider without dispatching anything.</summary>
/// <param name="composer">Draft editor.</param>
/// <param name="current">Resolves the current account and project.</param>
internal sealed class ProviderCommandsViewModel(ComposerViewModel composer, Func<NodeViewModel?> current) : ViewModel
{
    /// <summary>The account displayed when the draft was edited.</summary>
    private NodeProfile? _owner;

    /// <summary>Gets the matching provider commands.</summary>
    public SkillInfo[] Matches { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets the command destination or an explanation.</summary>
    public string Hint { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether the prompt looks like a command.</summary>
    public bool IsVisible { get; private set => Set(ref field, value); }

    /// <summary>Gets the draft that owns the ordinary text preference.</summary>
    public ComposerViewModel Draft => composer;

    /// <summary>Gets whether to run the command on its own provider.</summary>
    internal bool IsCommand => IsVisible && !composer.AsText;

    /// <summary>Refreshes the destination and suggestions after editing.</summary>
    internal void Refresh()
    {
        var prompt = composer.Prompt.TrimStart();
        var token = Token(prompt);
        IsVisible = token.StartsWith('/') && IsName(token.AsSpan(1));
        Matches = [];
        _owner = null;
        if (!IsVisible)
        {
            return;
        }

        var node = current();
        if (node is null || node.Agent.IsHosted)
        {
            Hint = "Choose an available local provider for commands or send as ordinary text.";
            return;
        }

        _owner = node.ToProfile();
        var prefix = token[1..];
        var commands = List(node.Agent);
        var exact = Array.Exists(commands, entry => entry.Name == prefix);
        Hint = exact ? $"Run /{prefix} on {node.FullName}" : $"Commands on {node.FullName} · Type to filter";
        if (token.Length == prompt.Length)
        {
            Matches = Array.FindAll(commands, entry => IsName(entry.Name) && entry.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }

        if (!exact && Matches.Length == 0)
        {
            Hint = $"No matching command on {node.FullName}. Edit the name or send as ordinary text.";
        }
    }

    /// <summary>Replaces only the command name, preserving the arguments.</summary>
    /// <param name="entry">Provider entry selected for review.</param>
    internal void Choose(SkillInfo entry)
    {
        if (!Matches.Contains(entry))
        {
            return;
        }

        var prompt = composer.Prompt.TrimStart();
        var rest = prompt[Token(prompt).Length..];
        composer.Prompt = $"/{entry.Name}{(rest.Length == 0 ? " " : rest)}";
    }

    /// <summary>Checks the same account still advertises the exact command at send time.</summary>
    /// <param name="profile">The actual destination.</param>
    /// <returns>Command name or empty for a regular message.</returns>
    /// <exception cref="InvalidOperationException">The destination or command is unavailable.</exception>
    internal string Resolve(NodeProfile profile)
    {
        if (!IsCommand)
        {
            return string.Empty;
        }

        var name = Token(composer.Prompt.TrimStart())[1..];
        if (_owner?.IsSameNode(profile) != true || current() is not { IsReady: true, Agent.IsHosted: false } node || !node.ToProfile().IsSameNode(profile))
        {
            Refresh();
            throw new InvalidOperationException("The command destination changed. Review the provider and try again.");
        }

        if (name.Length == 0 || !Array.Exists(List(node.Agent), entry => entry.Name == name))
        {
            throw new InvalidOperationException("Select a command advertised by this provider or choose ordinary text.");
        }

        return name;
    }

    /// <summary>Lists provider-native commands and Codex skills.</summary>
    /// <param name="agent">Selected account.</param>
    /// <returns>Entries advertised by this account.</returns>
    private static SkillInfo[] List(AgentInstallation agent) => agent.Kind == AgentKind.Codex ? [.. agent.Commands, .. agent.Skills] : agent.Commands;

    /// <summary>Finds the first word.</summary>
    /// <param name="prompt">Left-trimmed draft.</param>
    /// <returns>First word.</returns>
    private static string Token(string prompt)
    {
        var end = prompt.AsSpan().IndexOfAny(" \t\n\r");
        return end < 0 ? prompt : prompt[..end];
    }

    /// <summary>Distinguishes a command prefix from paths and links.</summary>
    /// <param name="name">Name without slash.</param>
    /// <returns>Whether the text can be a command prefix.</returns>
    private static bool IsName(ReadOnlySpan<char> name)
    {
        foreach (var character in name)
        {
            if (!char.IsLetterOrDigit(character) && character is not ('_' or '-' or ':' or '.'))
            {
                return false;
            }
        }

        return true;
    }
}
