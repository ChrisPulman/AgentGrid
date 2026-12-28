// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.App.Services;

/// <summary>Isolated accessibility settings, validated independently of host identities and task history.</summary>
internal sealed record DesktopPreferences
{
    /// <summary>Gets the shortcut text by stable command name.</summary>
    public Dictionary<string, string> Bindings { get; init; } = ShortcutMap.Defaults();

    /// <summary>Gets project-specific theme choices.</summary>
    public Dictionary<Guid, ThemeChoice> Projects { get; init; } = [];

    /// <summary>Gets orchestrator-specific theme choices.</summary>
    public Dictionary<Guid, ThemeChoice> Hosts { get; init; } = [];

    /// <summary>Gets a value indicating whether to reduce animation.</summary>
    public bool ReducedMotion { get; init; }

    /// <summary>Gets a value indicating whether to typeset supported formulas.</summary>
    public bool RenderMath { get; init; } = true;

    /// <summary>Gets the live region mode for tool calls.</summary>
    public int Announcements { get; init; } = 1;

    /// <summary>Loads the optional section without making unrelated Master settings unreadable.</summary>
    /// <param name="section">Untrusted settings object.</param>
    /// <param name="invalid">Whether recovery was required.</param>
    /// <returns>The validated snapshot or clean defaults.</returns>
    internal static DesktopPreferences Read(JsonElement? section, out bool invalid)
    {
        const int assertive = 2;
        invalid = false;
        if (section is null)
        {
            return new();
        }

        try
        {
            var value = section.Value.Deserialize(MasterJsonContext.Default.DesktopPreferences);
            if (value is { Bindings: not null, Announcements: >= 0 and <= assertive } && Valid(value.Projects) && Valid(value.Hosts)
                && ShortcutMap.Validate(value.Bindings).Length == 0)
            {
                return value;
            }
        }
        catch (JsonException)
        {
            // A malformed preference must never discard paired hosts or other settings.
        }

        invalid = true;
        return new();
    }

    /// <summary>Finds the effective theme for the current environment.</summary>
    /// <param name="project">Workspace identifier.</param>
    /// <param name="host">Selected orchestrator.</param>
    /// <param name="fallback">Desktop theme.</param>
    /// <returns>Host, project or desktop preference.</returns>
    internal ThemeChoice Resolve(Guid project, Guid host, ThemeChoice fallback) =>
        Hosts.TryGetValue(host, out var specific) ? specific : Projects.GetValueOrDefault(project, fallback);

    /// <summary>Checks stored override keys and theme values.</summary>
    /// <param name="entries">Saved overrides.</param>
    /// <returns>Whether every entry is supported.</returns>
    private static bool Valid(Dictionary<Guid, ThemeChoice>? entries)
    {
        if (entries is null || entries.ContainsKey(Guid.Empty))
        {
            return false;
        }

        foreach (var theme in entries.Values)
        {
            if (!Enum.IsDefined(theme))
            {
                return false;
            }
        }

        return true;
    }
}
