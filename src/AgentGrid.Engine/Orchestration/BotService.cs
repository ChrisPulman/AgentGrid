// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Serializes approval, fixed invocations, revocation and timer dispatch on the owning host.</summary>
/// <param name="folder">Private node folder.</param>
/// <param name="runtime">Local node authority.</param>
internal sealed partial class BotService(string folder, BotRuntime runtime) : IDisposable
{
    /// <summary>Shared denial for missing and private identities.</summary>
    private const string Denied = "This bot is unavailable to this pairing.";

    /// <summary>Serializes registry updates and the final dispatch decision.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>The private node registry.</summary>
    private readonly BotRegistry _registry = new(folder);

    /// <summary>Original project policy also applies to isolated copies.</summary>
    private readonly ProjectPolicies _policies = new(folder);

    /// <summary>Gets the registry for ordinary workspace authorization.</summary>
    internal BotRegistry Registry => _registry;

    /// <inheritdoc/>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public void Dispose() => _gate.Dispose();

    /// <summary>Runs a command only for the authenticated Master on this connection.</summary>
    /// <param name="master">Credential hash from the transport.</param>
    /// <param name="command">Bot operation.</param>
    /// <param name="token">Stops preparation.</param>
    /// <returns>The caller's filtered view.</returns>
    /// <exception cref="InvalidOperationException">Pairing is no longer valid.</exception>
    internal async Task<BotReply> ExecuteAsync(string master, BotCommand command, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (string.IsNullOrEmpty(master) || !runtime.Trusted(master))
            {
                throw new InvalidOperationException(Denied);
            }

            var entries = Reconcile();
            var message = await ApplyAsync(entries, master, command, token).ConfigureAwait(false);
            var caller = BotPolicy.Caller(master);
            List<BotCard> cards = [];
            foreach (var entry in _registry.Load())
            {
                var bot = entry.Definition;
                if (Secrets.AreEqual(master, entry.Owner))
                {
                    cards.Add(new(bot.Id, bot.Name, entry.Revoked, bot, entry.Runs));
                }
                else if (Allowed(entry, caller))
                {
                    cards.Add(new(bot.Id, bot.Name, false, null, []));
                }
            }

            return new(caller, [.. cards], message);
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Checks caller grants using the derived public identifier.</summary>
    /// <param name="entry">Approved identity.</param>
    /// <param name="caller">Derived fingerprint.</param>
    /// <returns>Whether a fixed invocation is permitted.</returns>
    private static bool Allowed(BotRegistryEntry entry, string caller) =>
        !entry.Revoked && (BotPolicy.Caller(entry.Owner) == caller || Array.IndexOf(entry.Definition.Callers, caller) >= 0);

    /// <summary>Identifies lifecycle commands restricted to the owner.</summary>
    /// <param name="action">Requested operation.</param>
    /// <returns>Whether the action ends automatic execution.</returns>
    private static bool IsStop(BotAction action) => action is BotAction.Revoke or BotAction.TakeOver;

    /// <summary>Handles the approved lifecycle without accepting mutable inputs on invocation.</summary>
    /// <param name="entries">Current registry.</param>
    /// <param name="master">Authenticated pairing.</param>
    /// <param name="command">Requested action.</param>
    /// <param name="token">Stops workspace preparation.</param>
    /// <returns>Action result.</returns>
    /// <exception cref="InvalidOperationException">The action is unavailable.</exception>
    private async Task<string> ApplyAsync(BotRegistryEntry[] entries, string master, BotCommand command, CancellationToken token)
    {
        if (command.Action == BotAction.List)
        {
            return "Bot list refreshed.";
        }

        if (command is { Action: BotAction.Create, Definition: { } proposal })
        {
            var approved = await BotPolicy.ApproveAsync(proposal, runtime, token).ConfigureAwait(false);
            BotPaths.Require(_registry, master, approved.Project.FindFolder(runtime.Host));
            _policies.RequireSupported(approved.Project.Id, approved.Project.FindFolder(runtime.Host));
            _registry.Save([.. entries, new(master, approved, false, [])]);
            return $"Approved {approved.Name}.";
        }

        var index = Array.FindIndex(entries, entry => entry.Definition.Id == command.Id);
        var caller = BotPolicy.Caller(master);
        if (index < 0 || command.Definition is not null || !Allowed(entries[index], caller))
        {
            throw new InvalidOperationException(Denied);
        }

        if (command.Action == BotAction.Run)
        {
            await DispatchAsync(entries, index, caller, false, token).ConfigureAwait(false);
            return "Started the approved task in its own worktree.";
        }

        if (!Secrets.AreEqual(entries[index].Owner, master) || !IsStop(command.Action))
        {
            throw new InvalidOperationException(Denied);
        }

        return Stop(entries, index, command.Action == BotAction.TakeOver);
    }

    /// <summary>Retires the identity before interrupting work so no schedule can restart it.</summary>
    /// <param name="entries">Current registry.</param>
    /// <param name="index">Selected identity.</param>
    /// <param name="takeOver">Whether the human is retaining the checkout.</param>
    /// <returns>The state transition.</returns>
    private string Stop(BotRegistryEntry[] entries, int index, bool takeOver)
    {
        var entry = entries[index];
        var bot = entry.Definition with { Callers = [], Schedule = null };
        entries[index] = entry with { Definition = bot, Revoked = true };
        _registry.Save(entries);
        foreach (var run in entry.Runs)
        {
            if (run.Active)
            {
                runtime.Find(run.TaskId)?.Stop(TaskEnd.Cancelled);
            }
        }

        return takeOver
            ? "Automation stopped. Refresh until the run ends, then continue in the retained worktree."
            : "Revoked callers and schedule. Cancellation requested for active work.";
    }
}
