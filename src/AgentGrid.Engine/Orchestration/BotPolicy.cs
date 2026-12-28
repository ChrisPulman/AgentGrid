// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Builds least-privilege bot requests from a stored definition and authenticated pairing.</summary>
internal static class BotPolicy
{
    /// <summary>Maximum approved callers per bot.</summary>
    private const int CallerLimit = 32;

    /// <summary>Permitted fingerprint digits.</summary>
    private static readonly System.Buffers.SearchValues<char> _digits = System.Buffers.SearchValues.Create("0123456789ABCDEF");

    /// <summary>Returns a shareable identifier without disclosing the host's credential hash.</summary>
    /// <param name="master">Authenticated local credential hash.</param>
    /// <returns>The public caller ID.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static string Caller(string master) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"AgentGrid bot caller v1\n{master}")));

    /// <summary>Approves only a fixed local project, a single installation and an explicit scope.</summary>
    /// <param name="bot">Proposed configuration.</param>
    /// <param name="runtime">Host authority.</param>
    /// <param name="token">Stops path checks.</param>
    /// <returns>The normalized persistent definition.</returns>
    /// <exception cref="InvalidOperationException">The proposed bot exceeds the node's limits.</exception>
    internal static async Task<BotDefinition> ApproveAsync(BotDefinition bot, BotRuntime runtime, CancellationToken token)
    {
        const int maximumName = 80;
        const int maximumText = 8000;
        RequireText(bot.Name, maximumName);
        RequireText(bot.Persona, maximumText);
        RequireText(bot.Prompt, maximumText);
        RequireAgent(bot, runtime);
        RequireCallers(bot.Callers);
        if (bot.Project is not { Folders: [var folder] } || folder.HostId != runtime.Host || bot.Project.Id == Guid.Empty)
        {
            throw new InvalidOperationException("Choose one project checkout on this bot's node.");
        }

        var root = await BotWorkspace.ValidateAsync(folder.Path, token).ConfigureAwait(false);
        var id = Guid.NewGuid();
        var project = new ProjectInfo(bot.Project.Id, bot.Project.Name, string.Empty, [new(runtime.Host, root)]);
        var agent = bot.Agent with { WorkingDirectory = string.Empty, Instructions = string.Empty, IsUltracode = false };
        var schedule = Schedule(bot.Schedule, id, bot.Prompt, runtime.Clock.GetUtcNow());
        return new(id, bot.Name.Trim(), bot.Persona.Trim(), bot.Prompt.Trim(), project, agent, bot.SharedMemory, [.. bot.Callers], schedule);
    }

    /// <summary>Checks current node limits on every dispatch.</summary>
    /// <param name="bot">Approved service.</param>
    /// <param name="runtime">Host authority.</param>
    /// <exception cref="InvalidOperationException">The installation cannot currently run.</exception>
    internal static void RequireAgent(BotDefinition bot, BotRuntime runtime)
    {
        if (bot.Agent is not { } agent || agent.HostId != runtime.Host || agent.Permission is < PermissionLevel.ReadOnly or > PermissionLevel.AutoEdit
            || agent.Permission > runtime.Limit() || !runtime.Available(agent.InstallationId))
        {
            throw new InvalidOperationException("Choose an available local agent with permissions allowed by this node.");
        }
    }

    /// <summary>Constructs one fresh isolated task without accepting caller-supplied arguments.</summary>
    /// <param name="bot">Approved service.</param>
    /// <param name="run">The retained worktree and task ID.</param>
    /// <returns>A one-provider request scoped to a unique workspace and memory identity.</returns>
    internal static TaskRequest CreateTask(BotDefinition bot, BotRun run)
    {
        var agent = bot.Agent with { WorkingDirectory = run.Workspace, Instructions = bot.Persona };
        var project = new ProjectInfo(bot.Project.Id, $"{bot.Name} · {bot.Project.Name}", string.Empty, [new(agent.HostId, run.Workspace)]);
        return new(run.TaskId, bot.Prompt, [agent], [], string.Empty, string.Empty) { BotId = bot.Id, Project = project, SharedMemory = bot.SharedMemory, AllowCloudMemory = false };
    }

    /// <summary>Checks one bounded instruction field.</summary>
    /// <param name="text">The approved text.</param>
    /// <param name="limit">Maximum length.</param>
    /// <exception cref="InvalidOperationException">The field is absent or too long.</exception>
    private static void RequireText(string text, int limit)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > limit || text.Contains('\0'))
        {
            throw new InvalidOperationException("Provide a name up to 80 characters and a persona and task up to 8,000 characters each.");
        }
    }

    /// <summary>Rejects wildcard or malformed caller grants.</summary>
    /// <param name="callers">Public caller fingerprints.</param>
    /// <exception cref="InvalidOperationException">The list is unsafe.</exception>
    private static void RequireCallers(string[] callers)
    {
        const int length = 64;
        if (callers is null || callers.Length > CallerLimit)
        {
            throw new InvalidOperationException("Approve at most 32 paired callers.");
        }

        foreach (var caller in callers)
        {
            if (caller is not { Length: length } || caller.AsSpan().ContainsAnyExcept(_digits))
            {
                throw new InvalidOperationException("Use the complete uppercase caller ID shown on the paired Master.");
            }
        }
    }

    /// <summary>Discards supplied runtime fields and derives a future UTC occurrence.</summary>
    /// <param name="input">Requested recurrence.</param>
    /// <param name="id">Service identity.</param>
    /// <param name="prompt">Fixed instructions.</param>
    /// <param name="now">Approval time.</param>
    /// <returns>The next occurrence.</returns>
    /// <exception cref="InvalidOperationException">The recurrence or start time is invalid.</exception>
    private static ScheduledTask? Schedule(ScheduledTask? input, Guid id, string prompt, DateTimeOffset now)
    {
        if (input is null)
        {
            return null;
        }

        if (!Enum.IsDefined(input.Repeat) || input.Start <= now.UtcDateTime || input.Start.Year >= DateTime.MaxValue.Year)
        {
            throw new InvalidOperationException("Choose a future UTC start time and a supported recurrence.");
        }

        var plan = new ScheduledTask(id, prompt, input.Repeat, DateTime.SpecifyKind(input.Start, DateTimeKind.Unspecified));
        return plan with { Next = SchedulePlan.FindNext(plan, now, TimeZoneInfo.Utc) };
    }
}
