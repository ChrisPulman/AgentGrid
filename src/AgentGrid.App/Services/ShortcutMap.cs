// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia.Input;

namespace AgentGrid.App.Services;

/// <summary>Provides platform defaults and validates user keyboard bindings.</summary>
internal static class ShortcutMap
{
    /// <summary>Returns a fresh complete platform-specific binding set.</summary>
    /// <returns>Command names and Avalonia key gesture strings.</returns>
    internal static Dictionary<string, string> Defaults()
    {
        var primary = OperatingSystem.IsMacOS() ? "Meta" : "Ctrl";
        return new(StringComparer.Ordinal)
        {
            [nameof(ShortcutCommand.QuickOpen)] = $"{primary}+P",
            [nameof(ShortcutCommand.FocusLeft)] = $"{primary}+Alt+Left",
            [nameof(ShortcutCommand.FocusRight)] = $"{primary}+Alt+Right",
            [nameof(ShortcutCommand.MoveLeft)] = $"{primary}+Alt+Shift+Left",
            [nameof(ShortcutCommand.MoveRight)] = $"{primary}+Alt+Shift+Right",
            [nameof(ShortcutCommand.FocusComposer)] = $"{primary}+Alt+C",
            [nameof(ShortcutCommand.FocusTasks)] = $"{primary}+Alt+T",
            [nameof(ShortcutCommand.FocusThread)] = $"{primary}+Alt+R",
            [nameof(ShortcutCommand.FocusDetails)] = $"{primary}+Alt+D",
            [nameof(ShortcutCommand.NextRegion)] = "F6",
            [nameof(ShortcutCommand.PreviousRegion)] = "Shift+F6",
            [nameof(ShortcutCommand.Preferences)] = $"{primary}+OemComma",
            [nameof(ShortcutCommand.NewTask)] = $"{primary}+N",
            [nameof(ShortcutCommand.TogglePanel)] = $"{primary}+J",
        };
    }

    /// <summary>Checks completeness, syntax, collisions and reserved gestures.</summary>
    /// <param name="bindings">The complete candidate binding set.</param>
    /// <returns>An actionable error, or empty text on success.</returns>
    internal static string Validate(Dictionary<string, string> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        foreach (var command in Enum.GetValues<ShortcutCommand>())
        {
            if (!bindings.ContainsKey(command.ToString()))
            {
                return $"Add the missing {Label(command)} binding, or leave its gesture empty to unbind it.";
            }
        }

        var used = new Dictionary<KeyGesture, string>();
        foreach (var binding in bindings)
        {
            var error = ValidateEntry(binding, used);
            if (error.Length != 0)
            {
                return error;
            }
        }

        return string.Empty;
    }

    /// <summary>Compiles valid gesture strings once for direct keyboard event lookup.</summary>
    /// <param name="bindings">The complete validated bindings.</param>
    /// <returns>Exact key and modifier pairs mapped to commands.</returns>
    internal static Dictionary<(Key Key, KeyModifiers Modifiers), ShortcutCommand> Compile(Dictionary<string, string> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        var result = new Dictionary<(Key Key, KeyModifiers Modifiers), ShortcutCommand>();
        if (Validate(bindings).Length != 0)
        {
            return result;
        }

        foreach (var binding in bindings)
        {
            if (TryParse(binding.Value, out var gesture) && Enum.TryParse<ShortcutCommand>(binding.Key, out var command))
            {
                result.Add((gesture.Key, gesture.KeyModifiers), command);
            }
        }

        return result;
    }

    /// <summary>Finds a configured command using an exact key and modifier match.</summary>
    /// <param name="bindings">The configured bindings.</param>
    /// <param name="key">The pressed key.</param>
    /// <param name="modifiers">The active modifiers.</param>
    /// <returns>The command, or null when no binding matches.</returns>
    internal static ShortcutCommand? Match(Dictionary<string, string> bindings, Key key, KeyModifiers modifiers)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        foreach (var binding in bindings)
        {
            if (Enum.TryParse<ShortcutCommand>(binding.Key, out var command) && Enum.IsDefined(command)
                && command.ToString() == binding.Key && TryParse(binding.Value, out var gesture)
                && gesture.Key == key && gesture.KeyModifiers == modifiers)
            {
                return command;
            }
        }

        return null;
    }

    /// <summary>Returns the human-readable command name.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The display label.</returns>
    internal static string Label(ShortcutCommand command) => command switch
    {
        ShortcutCommand.QuickOpen => "Quick open",
        ShortcutCommand.FocusLeft => "Focus left workspace",
        ShortcutCommand.FocusRight => "Focus right workspace",
        ShortcutCommand.MoveLeft => "Move tab left",
        ShortcutCommand.MoveRight => "Move tab right",
        ShortcutCommand.FocusComposer => "Focus composer",
        ShortcutCommand.FocusTasks => "Focus tasks",
        ShortcutCommand.FocusThread => "Focus thread",
        ShortcutCommand.FocusDetails => "Focus details",
        _ => NavigationLabel(command),
    };

    /// <summary>Returns a navigation command label.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The label.</returns>
    private static string NavigationLabel(ShortcutCommand command) => command switch
    {
        ShortcutCommand.NextRegion => "Next region",
        ShortcutCommand.PreviousRegion => "Previous region",
        ShortcutCommand.Preferences => "Preferences",
        ShortcutCommand.NewTask => "New task",
        ShortcutCommand.TogglePanel => "Toggle workspace panel",
        _ => command.ToString(),
    };

    /// <summary>Validates one binding and registers its normalized gesture.</summary>
    /// <param name="binding">The candidate entry.</param>
    /// <param name="used">Previously registered gestures.</param>
    /// <returns>The error or empty text.</returns>
    private static string ValidateEntry(KeyValuePair<string, string> binding, Dictionary<KeyGesture, string> used)
    {
        if (!Enum.TryParse<ShortcutCommand>(binding.Key, out var command) || !Enum.IsDefined(command) || command.ToString() != binding.Key)
        {
            return $"Remove unknown command '{binding.Key}'.";
        }

        if (binding.Value?.Length == 0)
        {
            return string.Empty;
        }

        if (!TryParse(binding.Value, out var gesture))
        {
            return $"Enter a valid gesture for {Label(command)}, such as Ctrl+Shift+L, or leave it empty.";
        }

        if (ShortcutReserved.Contains(gesture))
        {
            return $"Choose another gesture for {Label(command)}: '{binding.Value}' is reserved for typing, navigation, text editing, the operating system or dictation.";
        }

        return used.TryAdd(gesture, Label(command))
            ? string.Empty
            : $"Choose different gestures for {Label(command)} and {used[gesture]}. Both use '{binding.Value}'.";
    }

    /// <summary>Parses bounded gesture text without propagating invalid input errors.</summary>
    /// <param name="value">The gesture text.</param>
    /// <param name="gesture">The parsed gesture.</param>
    /// <returns>Whether parsing succeeded.</returns>
    private static bool TryParse(string? value, out KeyGesture gesture)
    {
        gesture = new(Key.None);
        if (string.IsNullOrWhiteSpace(value) || value.Length > 100)
        {
            return false;
        }

        try
        {
            gesture = KeyGesture.Parse(value);
            return gesture.Key != Key.None && Enum.IsDefined(gesture.Key);
        }
        catch (FormatException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
