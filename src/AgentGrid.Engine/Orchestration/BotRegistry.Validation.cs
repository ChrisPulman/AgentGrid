// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Bounds every persisted identity and rejects ambiguous ownership or run history.</summary>
internal sealed partial class BotRegistry
{
    /// <summary>Credential hashes have 256 bits encoded as hexadecimal.</summary>
    private const int HashLength = 64;

    /// <summary>Checks identities before either reading or writing the registry.</summary>
    /// <param name="entries">Complete registry.</param>
    /// <exception cref="InvalidDataException">Ownership or a definition is invalid.</exception>
    private static void Validate(BotRegistryEntry[] entries)
    {
        if (entries.Length > MaximumBots)
        {
            throw new InvalidDataException("The bot registry contains too many identities.");
        }

        HashSet<Guid> identities = [];
        HashSet<Guid> tasks = [];
        foreach (var entry in entries)
        {
            if (entry is null || entry.Definition is null || !identities.Add(entry.Definition.Id))
            {
                throw new InvalidDataException("The bot registry has an invalid or repeated identity.");
            }

            RequireText(entry.Owner, HashLength, required: true);
            ValidateDefinition(entry.Definition);
            ValidateRuns(entry, tasks);
        }
    }

    /// <summary>Checks text and approved capability settings.</summary>
    /// <param name="definition">Approved settings.</param>
    /// <exception cref="InvalidDataException">The definition is malformed.</exception>
    private static void ValidateDefinition(BotDefinition definition)
    {
        const int shortText = 256;
        const int longText = 32_768;
        if (definition.Id == Guid.Empty || definition.Project is null || definition.Agent is null || definition.Callers is null)
        {
            throw new InvalidDataException("The bot definition is incomplete.");
        }

        RequireText(definition.Name, shortText, required: true);
        RequireText(definition.Persona, longText, required: false);
        RequireText(definition.Prompt, longText, required: true);
        ValidateProject(definition.Project);
        ValidateAgent(definition.Agent);
        ValidateCallers(definition.Callers);
        ValidateSchedule(definition.Schedule);
    }

    /// <summary>Requires a single pinned project identity with bounded locations.</summary>
    /// <param name="project">Approved project.</param>
    /// <exception cref="InvalidDataException">The project is incomplete.</exception>
    private static void ValidateProject(ProjectInfo project)
    {
        const int pathLength = 4096;
        const int nameLength = 256;
        const int maximumFolders = 32;
        if (project.Id == Guid.Empty || project.Folders is null || project.Folders.Length is 0 or > maximumFolders)
        {
            throw new InvalidDataException("The bot project has no valid locations.");
        }

        RequireText(project.Name, nameLength, required: true);
        RequireText(project.Remote, pathLength, required: false);
        HashSet<Guid> hosts = [];
        foreach (var location in project.Folders)
        {
            if (location is null || location.HostId == Guid.Empty || !hosts.Add(location.HostId))
            {
                throw new InvalidDataException("The bot project has repeated or invalid hosts.");
            }

            RequireText(location.Path, pathLength, required: true);
        }
    }

    /// <summary>Bounds agent settings without accepting invalid permission levels.</summary>
    /// <param name="agent">Approved provider configuration.</param>
    /// <exception cref="InvalidDataException">The provider configuration is incomplete.</exception>
    private static void ValidateAgent(NodeProfile agent)
    {
        const int shortText = 256;
        const int pathLength = 4096;
        const int instructionsLength = 32_768;
        if (agent.HostId == Guid.Empty || !Enum.IsDefined(agent.Permission))
        {
            throw new InvalidDataException("The bot agent has no valid host or permissions.");
        }

        RequireText(agent.InstallationId, shortText, required: true);
        RequireText(agent.Name, shortText, required: true);
        RequireText(agent.Model, shortText, required: false);
        RequireText(agent.Effort, shortText, required: false);
        RequireText(agent.WorkingDirectory, pathLength, required: false);
        RequireText(agent.Instructions, instructionsLength, required: false);
    }

    /// <summary>Retains bounded distinct caller identifiers.</summary>
    /// <param name="callers">Public hashes of caller credentials.</param>
    /// <exception cref="InvalidDataException">The caller list is invalid.</exception>
    private static void ValidateCallers(string[] callers)
    {
        const int maximumCallers = 100;
        if (callers.Length > maximumCallers)
        {
            throw new InvalidDataException("The bot has too many approved callers.");
        }

        HashSet<string> known = [];
        foreach (var caller in callers)
        {
            RequireHash(caller);
            if (!known.Add(caller))
            {
                throw new InvalidDataException("The bot caller is repeated.");
            }
        }
    }

    /// <summary>Checks schedule metadata while leaving schedule authorization to the service.</summary>
    /// <param name="schedule">Optional schedule.</param>
    /// <exception cref="InvalidDataException">The schedule is malformed.</exception>
    private static void ValidateSchedule(ScheduledTask? schedule)
    {
        const int promptLength = 32_768;
        if (schedule is null)
        {
            return;
        }

        if (schedule.Id == Guid.Empty || !Enum.IsDefined(schedule.Repeat))
        {
            throw new InvalidDataException("The bot schedule is invalid.");
        }

        RequireText(schedule.Prompt, promptLength, required: false);
        RequireText(schedule.Problem, promptLength, required: false);
    }

    /// <summary>Requires every execution to belong to its bot with a unique task identifier.</summary>
    /// <param name="entry">Registry entry.</param>
    /// <param name="tasks">Previously seen task identities.</param>
    /// <exception cref="InvalidDataException">The history is invalid.</exception>
    private static void ValidateRuns(BotRegistryEntry entry, HashSet<Guid> tasks)
    {
        const int pathLength = 4096;
        const int statusLength = 4096;
        if (entry.Runs is null || entry.Runs.Length > MaximumRuns)
        {
            throw new InvalidDataException("The bot run history exceeds its limit.");
        }

        foreach (var run in entry.Runs)
        {
            if (run is null || run.BotId != entry.Definition.Id || run.TaskId == Guid.Empty || !tasks.Add(run.TaskId))
            {
                throw new InvalidDataException("A bot execution has invalid ownership or a repeated task.");
            }

            RequireHash(run.Caller);
            RequireText(run.Workspace, pathLength, required: true);
            RequireText(run.Status, statusLength, required: true);
        }
    }

    /// <summary>Requires an uppercase SHA256 identifier without retaining a caller secret.</summary>
    /// <param name="value">Public caller identifier.</param>
    /// <exception cref="InvalidDataException">The identifier is invalid.</exception>
    private static void RequireHash(string value)
    {
        if (value is null || value.Length != HashLength)
        {
            throw new InvalidDataException("A bot caller identifier is invalid.");
        }

        foreach (var character in value)
        {
            if (!char.IsAsciiHexDigitUpper(character))
            {
                throw new InvalidDataException("A bot caller identifier is invalid.");
            }
        }
    }

    /// <summary>Bounds text and rejects embedded NUL characters.</summary>
    /// <param name="value">Stored text.</param>
    /// <param name="limit">Character limit.</param>
    /// <param name="required">Whether nonblank content is required.</param>
    /// <exception cref="InvalidDataException">The field is malformed.</exception>
    private static void RequireText(string value, int limit, bool required)
    {
        if (value is null || value.Length > limit || value.Contains('\0') || (required && string.IsNullOrWhiteSpace(value)))
        {
            throw new InvalidDataException("The bot registry contains an invalid text field.");
        }
    }
}
