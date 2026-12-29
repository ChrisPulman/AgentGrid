// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Engine.Settings;

/// <summary>Creates opt-in local accounts with dedicated provider settings and no background service.</summary>
internal static class AccountProfiles
{
    /// <summary>Creates a new, disabled account. An existing provider installation is reused.</summary>
    /// <param name="store">The owning node.</param>
    /// <param name="settings">The current settings.</param>
    /// <param name="kind">The local provider.</param>
    /// <param name="name">The account label.</param>
    /// <param name="program">An optional executable override.</param>
    /// <returns>The settings to save.</returns>
    /// <exception cref="InvalidOperationException">The provider or profile is unavailable.</exception>
    internal static NodeSettings Create(NodeStore store, NodeSettings settings, AgentKind kind, string name, string? program)
    {
        if (kind is not (AgentKind.Codex or AgentKind.Claude))
        {
            throw new InvalidOperationException("Choose Codex or Claude for a local account profile.");
        }

        var home = Path.GetFullPath(Path.Combine(store.Folder, "profiles", Guid.NewGuid().ToString("N")));
        string[] options = string.IsNullOrWhiteSpace(program) ? [$"home={home}"] : [$"home={home}", $"path={Path.GetFullPath(program)}"];
        var updated = SettingsEditor.AddAgent(settings, kind, name, options);
        updated.Agents[^1] = updated.Agents[^1] with { IsAccountProfile = true };
        var disabled = SettingsEditor.EnableAgent(updated, name, isEnabled: false)
            ?? throw new InvalidOperationException("The new account could not be registered.");

        PrivateFile.CreateFolder(home);
        return disabled;
    }

    /// <summary>Runs a local provider's interactive login or status check with the same environment as tasks.</summary>
    /// <param name="agent">The configured account.</param>
    /// <param name="login">Whether to sign in first.</param>
    /// <returns>The provider exit code. Output goes directly to the user's terminal.</returns>
    /// <exception cref="InvalidOperationException">The selected agent is not a local account profile.</exception>
    internal static async Task<int> AuthenticateAsync(AgentSpec agent, bool login)
    {
        if (!agent.IsAccountProfile || agent.Cloud.Length > 0 || agent.Kind is not (AgentKind.Codex or AgentKind.Claude))
        {
            throw new InvalidOperationException("Select a local Codex or Claude account profile.");
        }

        var start = new ProcessStartInfo(agent.Path) { UseShellExecute = false };
        AgentEnvironment.Apply(start, agent);
        start.WorkingDirectory = agent.Environment[AgentProducts.GetHomeVariable(agent.Kind)];
        if (agent.Kind == AgentKind.Claude)
        {
            start.ArgumentList.Add("auth");
        }

        if (login)
        {
            start.ArgumentList.Add("login");
            var code = await RunAsync(start).ConfigureAwait(false);
            if (code != 0)
            {
                return code;
            }

            start.ArgumentList.RemoveAt(start.ArgumentList.Count - 1);
        }

        if (agent.Kind == AgentKind.Codex)
        {
            start.ArgumentList.Add("login");
        }

        start.ArgumentList.Add("status");
        return await RunAsync(start).ConfigureAwait(false);
    }

    /// <summary>Inherits the terminal without collecting provider credentials or prompts.</summary>
    /// <param name="start">The interactive command.</param>
    /// <returns>The process result.</returns>
    /// <exception cref="InvalidOperationException">The program could not start.</exception>
    private static async Task<int> RunAsync(ProcessStartInfo start)
    {
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the provider.");
        var status = await process.WaitForExitStatusAsync(CancellationToken.None).ConfigureAwait(false);
        return status.ExitCode;
    }
}
