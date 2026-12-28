// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Launches isolated runs and persists their outcome independently of any connected Master.</summary>
internal sealed partial class BotService
{
    /// <summary>How often to check scheduled work and pairing revocations.</summary>
    private static readonly TimeSpan _interval = TimeSpan.FromSeconds(5);

    /// <summary>Checks work while the node is online.</summary>
    /// <param name="token">Node shutdown.</param>
    /// <returns>The scheduling loop.</returns>
    internal async Task RunAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(_interval, runtime.Clock);
        while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
        {
            try
            {
                await CheckAsync(token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceError("Bot registry check failed. {0}", error.Message);
            }
        }
    }

    /// <summary>Runs due schedules under their original authenticated owner.</summary>
    /// <param name="token">Node shutdown.</param>
    /// <returns>The serialized check.</returns>
    internal async Task CheckAsync(CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var entries = Reconcile();
            for (var index = 0; index < entries.Length; index++)
            {
                var entry = entries[index];
                if (entry.Revoked || !(entry.Definition.Schedule?.Next <= runtime.Clock.GetUtcNow()) || Array.Exists(entry.Runs, static run => run.Active))
                {
                    continue;
                }

                await RunScheduledAsync(entries, index, token).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Reports a failed scheduled start and advances the recurrence without a retry loop.</summary>
    /// <param name="entries">Current identities.</param>
    /// <param name="index">Due bot.</param>
    /// <param name="token">Node shutdown.</param>
    /// <returns>The dispatch attempt.</returns>
    private async Task RunScheduledAsync(BotRegistryEntry[] entries, int index, CancellationToken token)
    {
        var caller = BotPolicy.Caller(entries[index].Owner);
        var schedule = entries[index].Definition.Schedule!;
        try
        {
            await DispatchAsync(entries, index, caller, true, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            var entry = entries[index];
            var next = Advance(schedule) with { Problem = error.Message };
            entries[index] = entry with { Definition = entry.Definition with { Schedule = next } };
            _registry.Save(entries);
        }
    }

    /// <summary>Checks current permissions before creating and before starting an isolated run.</summary>
    /// <param name="entries">Registry snapshot.</param>
    /// <param name="index">Selected bot.</param>
    /// <param name="caller">Authenticated public caller ID.</param>
    /// <param name="scheduled">Whether to advance the timer.</param>
    /// <param name="token">Stops worktree creation.</param>
    /// <returns>The durable start.</returns>
    /// <exception cref="InvalidOperationException">The identity is busy or no longer approved.</exception>
    private async Task DispatchAsync(BotRegistryEntry[] entries, int index, string caller, bool scheduled, CancellationToken token)
    {
        var entry = entries[index];
        var bot = entry.Definition;
        if (Array.Exists(entry.Runs, static run => run.Active))
        {
            throw new InvalidOperationException("This bot is already running.");
        }

        var root = bot.Project.FindFolder(runtime.Host);
        _policies.RequireSupported(bot.Project.Id, root);
        BotPolicy.RequireAgent(bot, runtime);
        var id = Guid.NewGuid();
        var workspace = await BotWorkspace.CreateAsync(root, bot.Id, id, token).ConfigureAwait(false);
        if (!runtime.Trusted(entry.Owner))
        {
            throw new InvalidOperationException(Denied);
        }

        BotPolicy.RequireAgent(bot, runtime);
        var run = new BotRun(bot.Id, id, runtime.Clock.GetUtcNow(), caller, workspace, "Starting", true);
        var previous = entry.Runs.AsSpan(0, Math.Min(entry.Runs.Length, BotRegistry.MaximumRuns - 1));
        var definition = scheduled ? bot with { Schedule = Advance(bot.Schedule!) } : bot;
        entries[index] = entry with { Definition = definition, Runs = [run, .. previous] };
        _registry.Save(entries);
        runtime.Start(BotPolicy.CreateTask(bot, run), entry.Owner);
    }

    /// <summary>Computes the next UTC run once per occurrence.</summary>
    /// <param name="schedule">Consumed occurrence.</param>
    /// <returns>Updated timer.</returns>
    private ScheduledTask Advance(ScheduledTask schedule)
    {
        var now = runtime.Clock.GetUtcNow();
        return schedule with { Next = SchedulePlan.FindNext(schedule, now, TimeZoneInfo.Utc), Last = now, Problem = string.Empty };
    }

    /// <summary>Updates observed states and cancels unpaired identities.</summary>
    /// <returns>Current durable history.</returns>
    private BotRegistryEntry[] Reconcile()
    {
        var entries = _registry.Load();
        var changed = false;
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            if (!entry.Revoked && !runtime.Trusted(entry.Owner))
            {
                _ = Stop(entries, index, false);
            }

            for (var position = 0; position < entry.Runs.Length; position++)
            {
                var run = entry.Runs[position];
                if (!run.Active)
                {
                    continue;
                }

                var task = runtime.Find(run.TaskId);
                var next = run with { Active = task is { IsDone: false }, Status = task?.Log.Phase.ToString() ?? "Interrupted" };
                if (run == next)
                {
                    continue;
                }

                entry.Runs[position] = next;
                changed = true;
            }
        }

        if (changed)
        {
            _registry.Save(entries);
        }

        return entries;
    }
}
