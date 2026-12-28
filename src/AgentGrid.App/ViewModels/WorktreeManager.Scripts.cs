// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.ViewModels;

/// <summary>Reviews the exact script before passing it to the platform shell.</summary>
internal sealed partial class WorktreeManager
{
    /// <summary>Reviews the saved setup command.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void RunSetup() => Review(Selected?.Options.Setup, false);

    /// <summary>Reviews the saved teardown command.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void RunTeardown() => Review(Selected?.Options.Teardown, true);

    /// <summary>Reviews a named command from this checkout's snapshot.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void RunScript()
    {
        if (Selected is { } entry && ScriptName is { } name && ParseScripts(entry.Options.Scripts).TryGetValue(name, out var command))
        {
            Review(command, false);
        }
        else
        {
            Status = "Choose a saved script first.";
        }
    }

    /// <summary>Identifies the shell, permissions and complete command.</summary>
    /// <param name="script">The exact script.</param>
    /// <returns>The review text.</returns>
    private static string ScriptPreview(string script) => script.Length == 0
        ? "No script."
        : $"Runs as your local account in {WorktreeScript.Shell}. Changes cannot be rolled back. Only approve trusted code.\n\n{script}";

    /// <summary>Captures the selected checkout and command together.</summary>
    /// <param name="command">The reviewed command.</param>
    /// <param name="teardown">Whether to require a clean and idle checkout.</param>
    private void Review(string? command, bool teardown)
    {
        if (Selected is not { Archived: false } entry || string.IsNullOrWhiteSpace(command))
        {
            Status = "Select an active checkout with a saved command.";
            return;
        }

        var text = $"{entry.Branch}\n{entry.Target}\n{ScriptPreview(command)}";
        Confirm.Ask("Run local script?", text, "Run script", () => _ = RunAsync(token => ExecuteAsync(entry, command, teardown, token)));
    }

    /// <summary>Rechecks identity and permissions at execution time.</summary>
    /// <param name="entry">The registered checkout.</param>
    /// <param name="command">The reviewed command.</param>
    /// <param name="teardown">Whether to require a clean and idle checkout.</param>
    /// <param name="token">Operation cancellation.</param>
    /// <returns>The worktree operation.</returns>
    /// <exception cref="IOException">Local changes prevent teardown.</exception>
    private async Task ExecuteAsync(WorktreeEntry entry, string command, bool teardown, CancellationToken token)
    {
        var changes = await TaskWorktrees.InspectAsync(Root, entry.Target, entry.Branch, token);
        if (teardown)
        {
            _main.RequireIdleWorktree(entry);
            if (changes.Length > 0)
            {
                throw new IOException("Resolve local changes before teardown.");
            }
        }

        RequireWrite(command);
        Details = await WorktreeScript.RunAsync(entry.Target, command, true, token);
        Status = "Script completed.";
    }
}
