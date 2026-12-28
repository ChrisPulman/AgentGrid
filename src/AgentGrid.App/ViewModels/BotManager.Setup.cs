// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Builds a reviewed local definition from untrusted text.</summary>
internal sealed partial class BotManager
{
    /// <summary>Gets the available recurrence options.</summary>
    public static string[] Timers { get; } = ["Manual only", .. ScheduleViewModel.Repeats];

    /// <summary>Gets the permitted abilities.</summary>
    public static PermissionLevel[] Abilities { get; } = [PermissionLevel.ReadOnly, PermissionLevel.Supervised, PermissionLevel.AutoEdit];

    /// <summary>Gets the projects with a checkout here.</summary>
    public ProjectViewModel[] Projects { get; }

    /// <summary>Gets local installations.</summary>
    public NodeViewModel[] Agents { get; }

    /// <summary>Gets or sets the proposed project.</summary>
    public ProjectViewModel? Project { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the proposed agent.</summary>
    public NodeViewModel? Agent { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the proposed ability.</summary>
    public PermissionLevel Ability { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the proposed memory.</summary>
    public bool Memory { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the proposed repeat.</summary>
    public int Repeat { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the proposed name.</summary>
    public string Name { get; set => Set(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets or sets the proposed persona.</summary>
    public string Persona { get; set => Set(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets or sets the proposed prompt.</summary>
    public string Prompt { get; set => Set(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets or sets the proposed grants.</summary>
    public string Grants { get; set => Set(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets or sets the proposed start.</summary>
    public string Start { get; set => Set(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets or sets the proposed json.</summary>
    public string Json { get; set => Set(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets whether all required text is present.</summary>
    private bool Complete => !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Persona) && !string.IsNullOrWhiteSpace(Prompt);

    /// <summary>Loads editable text and discards all previous grants.</summary>
    internal void Preview()
    {
        try
        {
            var preview = BotImport.Read(Json);
            Clear();
            Name = preview.Name;
            Persona = preview.Persona;
            Prompt = preview.Prompt;
            Status = preview.Warning;
        }
        catch (InvalidOperationException error)
        {
            Status = error.Message;
        }
    }

    /// <summary>Reviews every field before creating a durable identity.</summary>
    internal void Review()
    {
        if (Agent is not { } agent || Project?.Info is not { } info || !Complete)
        {
            Status = "Enter a name, persona and task. Choose a local agent and Git project.";
            return;
        }

        ScheduledTask? timer = null;
        if (Repeat > 0)
        {
            if (!DateTime.TryParseExact(Start.Trim(), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) || date <= TimeProvider.System.GetUtcNow().UtcDateTime)
            {
                Status = "Enter a future UTC start using yyyy-MM-dd HH:mm.";
                return;
            }

            timer = new(Guid.Empty, Prompt, (ScheduleRepeat)(Repeat - 1), date);
        }

        var profile = agent.ToProfile() with { Permission = Ability, Instructions = string.Empty, WorkingDirectory = string.Empty, IsUltracode = false };
        var path = info.FindFolder(_host.Saved.Id);
        var project = new ProjectInfo(info.Id, info.Name, string.Empty, [new(_host.Saved.Id, path)]);
        var callers = Grants.ToUpperInvariant().Split([' ', '\r', '\n', ',', '\t'], StringSplitOptions.RemoveEmptyEntries);
        BotDefinition definition = new(Guid.Empty, Name, Persona, Prompt, project, profile, Memory, callers, timer);
        var timing = timer is null ? Timers[0] : $"{timer.Repeat} from {Start} UTC";
        var details = $"{HostName} · {agent.Name} · {Ability}\n{path}\n{timing} · {(Memory ? "Memory per run" : "Memory off")}\n"
            + $"Additional callers ({callers.Length})\n{string.Join('\n', callers)}\nPersona\n{Persona}\nTask\n{Prompt}";
        Confirm.Ask($"Approve {Name}?", details, "Approve bot", () => _ = ExecuteAsync(new(BotAction.Create, Guid.Empty) { Definition = definition }));
    }

    /// <summary>Returns the editor to its least privileged defaults.</summary>
    private void Clear()
    {
        Project = null;
        Agent = null;
        Ability = PermissionLevel.ReadOnly;
        Repeat = 0;
        Memory = false;
        Start = string.Empty;
        Grants = string.Empty;
        Json = string.Empty;
        Name = string.Empty;
        Persona = string.Empty;
        Prompt = string.Empty;
    }
}
