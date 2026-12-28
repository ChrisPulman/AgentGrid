// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;

namespace AgentGrid.App.Services;

/// <summary>An inert preview of a bot definition that requires local configuration.</summary>
/// <param name="Name">Imported display name.</param>
/// <param name="Persona">Imported persona text.</param>
/// <param name="Prompt">Imported task text.</param>
/// <param name="Warning">Disabled settings that require local approval.</param>
internal sealed record BotImport(string Name, string Persona, string Prompt, string Warning)
{
    /// <summary>The maximum UTF-8 size of an imported definition.</summary>
    private const int MaximumBytes = 131_072;

    /// <summary>The largest imported persona or task.</summary>
    private const int MaximumText = 16_384;

    /// <summary>The maximum display name length.</summary>
    private const int MaximumName = 120;

    /// <summary>The maximum JSON nesting depth.</summary>
    private const int MaximumDepth = 16;

    /// <summary>The notice never includes imported secrets, paths or executable settings.</summary>
    private const string Disabled = "Preview only. Imported privileges, schedules, accounts, callers, workspace, memory and tools are disabled. "
        + "Configure and approve them locally. Unknown settings are ignored.";

    /// <summary>Reads text fields without applying any imported actions or permissions.</summary>
    /// <param name="json">The definition pasted by the user.</param>
    /// <returns>A bounded preview for editable text fields.</returns>
    /// <exception cref="InvalidOperationException">The definition is ambiguous, malformed or too large.</exception>
    internal static BotImport Read(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaximumBytes || Encoding.UTF8.GetByteCount(json) > MaximumBytes)
        {
            throw new InvalidOperationException("Import a bot JSON object up to 128 KiB.");
        }

        try
        {
            using var document = JsonDocument.Parse(json, new() { MaxDepth = MaximumDepth });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException("Import one bot JSON object.");
            }

            RequireUnique(document.RootElement);
            return Preview(document.RootElement);
        }
        catch (JsonException error)
        {
            throw new InvalidOperationException("The bot definition is not valid JSON within the import limits.", error);
        }
    }

    /// <summary>Collects the three editable text fields from an inert JSON object.</summary>
    /// <param name="root">The validated root object.</param>
    /// <returns>The proposed fields.</returns>
    /// <exception cref="InvalidOperationException">Text aliases repeat or the name is missing.</exception>
    private static BotImport Preview(JsonElement root)
    {
        var name = string.Empty;
        var persona = string.Empty;
        var prompt = string.Empty;
        HashSet<string> aliases = [];
        foreach (var property in root.EnumerateObject())
        {
            var field = Field(property.Name);
            if (field.Length == 0)
            {
                continue;
            }

            if (!aliases.Add(field))
            {
                throw new InvalidOperationException("The imported bot repeats a text field or alias.");
            }

            var text = ReadText(property.Value, field == nameof(Name) ? MaximumName : MaximumText);
            switch (field)
            {
                case nameof(Name):
                    {
                        name = text;
                        break;
                    }

                case nameof(Persona):
                    {
                        persona = text;
                        break;
                    }

                case nameof(Prompt):
                    {
                        prompt = text;
                        break;
                    }
            }
        }

        if (name.Length == 0)
        {
            throw new InvalidOperationException("The imported bot needs a display name.");
        }

        return new(name, persona, prompt, Disabled);
    }

    /// <summary>Maps supported inert aliases to their editable field.</summary>
    /// <param name="name">The JSON key.</param>
    /// <returns>The recognized field or an empty value.</returns>
    private static string Field(string name) => name.ToUpperInvariant() switch
    {
        "NAME" or "DISPLAYNAME" or "DISPLAY_NAME" => nameof(Name),
        "PERSONA" or "SYSTEMPROMPT" or "SYSTEM_PROMPT" or "INSTRUCTIONS" => nameof(Persona),
        "PROMPT" or "INITIALPROMPT" or "INITIAL_PROMPT" or "TASK" => nameof(Prompt),
        _ => string.Empty,
    };

    /// <summary>Validates bounded text while preserving its contents for review.</summary>
    /// <param name="value">The imported value.</param>
    /// <param name="limit">The permitted character count.</param>
    /// <returns>The literal text.</returns>
    /// <exception cref="InvalidOperationException">The field is not bounded text.</exception>
    private static string ReadText(JsonElement value, int limit)
    {
        if (value.ValueKind != JsonValueKind.String)
        {
            throw new InvalidOperationException("Bot name, persona and prompt fields must contain text.");
        }

        var text = value.GetString() ?? string.Empty;
        if (text.Length > limit || text.Contains('\0', StringComparison.Ordinal))
        {
            throw new InvalidOperationException("An imported bot text field exceeds its limits or contains a null character.");
        }

        return text;
    }

    /// <summary>Rejects duplicate property names even in settings that will remain disabled.</summary>
    /// <param name="element">The current JSON node.</param>
    /// <exception cref="InvalidOperationException">A property is repeated.</exception>
    private static void RequireUnique(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray())
            {
                RequireUnique(child);
            }

            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        HashSet<string> names = [with(StringComparer.OrdinalIgnoreCase)];
        foreach (var property in element.EnumerateObject())
        {
            if (!names.Add(property.Name))
            {
                throw new InvalidOperationException("The imported bot repeats a JSON property.");
            }

            RequireUnique(property.Value);
        }
    }
}
