// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AgentGrid.App.Plugins;

/// <summary>A validated, declarative plugin contribution without executable capabilities.</summary>
/// <param name="Id">The publisher-qualified plugin identifier.</param>
/// <param name="Author">The publisher slug.</param>
/// <param name="Version">The three-component plugin version.</param>
/// <param name="Name">The display name.</param>
/// <param name="Panel">Optional plain panel text.</param>
/// <param name="Accent">Optional theme accent.</param>
/// <param name="Extension">Optional editor file extension.</param>
/// <param name="Language">Optional language label.</param>
/// <param name="Snippet">Optional editor insertion text.</param>
internal sealed partial record PluginManifest(string Id, string Author, string Version, string Name, string Panel, string Accent, string Extension, string Language, string Snippet)
{
    /// <summary>The panel schema member and permission.</summary>
    private const string PanelKey = "panel";

    /// <summary>The language schema member and permission.</summary>
    private const string LanguageKey = "language";

    /// <summary>Gets the capabilities disclosed before a plugin is trusted.</summary>
    internal string[] Permissions { get; } = BuildPermissions(Panel, Accent, Language, Snippet);

    /// <summary>Parses an untrusted manifest with a closed, bounded schema.</summary>
    /// <param name="json">The manifest JSON.</param>
    /// <returns>The validated manifest.</returns>
    /// <exception cref="InvalidDataException">The manifest violates the supported schema.</exception>
    internal static PluginManifest Parse(string json)
    {
        const int maximumJsonLength = 32_768;
        const int maximumDepth = 2;
        if (string.IsNullOrWhiteSpace(json) || json.Length > maximumJsonLength)
        {
            throw new InvalidDataException("The plugin manifest is empty or too large.");
        }

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = maximumDepth });
            return ParseDocument(document.RootElement);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The plugin manifest is not valid JSON.", exception);
        }
    }

    /// <summary>Computes permission labels for the declared contributions.</summary>
    /// <param name="panel">Panel text.</param>
    /// <param name="accent">Theme color.</param>
    /// <param name="language">Language label.</param>
    /// <param name="snippet">Editor text.</param>
    /// <returns>The requested capabilities.</returns>
    private static string[] BuildPermissions(string panel, string accent, string language, string snippet)
    {
        var permissions = new List<string>();
        if (panel.Length > 0)
        {
            permissions.Add(PanelKey);
        }

        if (accent.Length > 0)
        {
            permissions.Add("theme");
        }

        if (language.Length > 0)
        {
            permissions.Add(LanguageKey);
        }

        if (snippet.Length > 0)
        {
            permissions.Add("editor");
        }

        return [.. permissions];
    }

    /// <summary>Validates the closed root object before reading contribution values.</summary>
    /// <param name="root">The JSON root.</param>
    /// <returns>A manifest containing only validated values.</returns>
    /// <exception cref="InvalidDataException">A schema value is invalid.</exception>
    private static PluginManifest ParseDocument(JsonElement root)
    {
        const int maximumIdLength = 128;
        const int maximumAuthorLength = 64;
        const int maximumVersionLength = 32;
        const int maximumLabelLength = 80;
        const int maximumPanelLength = 2_048;
        const int accentLength = 7;
        const int maximumExtensionLength = 17;
        const int maximumSnippetLength = 8_192;
        ValidateProperties(root);
        if (!root.TryGetProperty("apiVersion", out var api) || api.ValueKind != JsonValueKind.Number || api.GetRawText() != "1")
        {
            throw new InvalidDataException("The plugin apiVersion must be the integer 1.");
        }

        var id = ReadText(root, "id", maximumIdLength, required: true);
        var author = ReadText(root, "author", maximumAuthorLength, required: true);
        var version = ReadText(root, "version", maximumVersionLength, required: true);
        if (!IdPattern().IsMatch(id) || !AuthorPattern().IsMatch(author) || !id.StartsWith($"{author}.", StringComparison.Ordinal) || !VersionPattern().IsMatch(version))
        {
            throw new InvalidDataException("The plugin identity or version is invalid.");
        }

        var name = ReadText(root, "name", maximumLabelLength, required: true);
        var panel = ReadText(root, PanelKey, maximumPanelLength);
        var accent = ReadText(root, "accent", accentLength);
        var extension = ReadText(root, "extension", maximumExtensionLength);
        var language = ReadText(root, LanguageKey, maximumLabelLength);
        var snippet = ReadText(root, "snippet", maximumSnippetLength, multiline: true);
        ValidateContributions(panel, accent, extension, language, snippet);
        return new(id, author, version, name, panel, accent, extension, language, snippet);
    }

    /// <summary>Rejects unknown, duplicate and non-object schema members.</summary>
    /// <param name="root">The JSON root.</param>
    /// <exception cref="InvalidDataException">The root or a property is invalid.</exception>
    private static void ValidateProperties(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("The plugin manifest must be an object.");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        string[] allowed = ["apiVersion", "id", "author", "version", "name", PanelKey, "accent", "extension", LanguageKey, "snippet"];
        foreach (var property in root.EnumerateObject())
        {
            if (!seen.Add(property.Name) || !allowed.Contains(property.Name, StringComparer.Ordinal))
            {
                throw new InvalidDataException("The plugin manifest contains an unknown or duplicate property.");
            }
        }
    }

    /// <summary>Reads bounded text while rejecting invisible spoofing and control characters.</summary>
    /// <param name="root">The root object.</param>
    /// <param name="key">The schema member.</param>
    /// <param name="maximumLength">The length bound.</param>
    /// <param name="required">Whether the member is mandatory.</param>
    /// <param name="multiline">Whether editor whitespace is permitted.</param>
    /// <returns>The value, or an empty string for an absent optional member.</returns>
    /// <exception cref="InvalidDataException">The text is missing or invalid.</exception>
    private static string ReadText(JsonElement root, string key, int maximumLength, bool required = false, bool multiline = false)
    {
        if (!root.TryGetProperty(key, out var element))
        {
            return required ? throw new InvalidDataException($"The plugin {key} is required.") : string.Empty;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException($"The plugin {key} must be text.");
        }

        var value = element.GetString()!;
        if (value.Length > maximumLength || string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidDataException($"The plugin {key} is empty or too large.");
        }

        foreach (var character in value)
        {
            if (IsUnsupportedCharacter(character, multiline))
            {
                throw new InvalidDataException($"The plugin {key} contains unsupported characters.");
            }
        }

        return value;
    }

    /// <summary>Identifies control characters and invisible formatting.</summary>
    /// <param name="character">A text character.</param>
    /// <param name="multiline">Whether editor whitespace is permitted.</param>
    /// <returns>Whether the character must be rejected.</returns>
    private static bool IsUnsupportedCharacter(char character, bool multiline)
    {
        if (multiline && character is '\r' or '\n' or '\t')
        {
            return false;
        }

        var category = char.GetUnicodeCategory(character);
        return char.IsControl(character) || category is UnicodeCategory.Format or UnicodeCategory.Surrogate
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
    }

    /// <summary>Checks contribution relationships and their restricted scalar formats.</summary>
    /// <param name="panel">Panel text.</param>
    /// <param name="accent">Theme accent.</param>
    /// <param name="extension">File extension.</param>
    /// <param name="language">Language label.</param>
    /// <param name="snippet">Editor insertion text.</param>
    /// <exception cref="InvalidDataException">A contribution is invalid.</exception>
    private static void ValidateContributions(string panel, string accent, string extension, string language, string snippet)
    {
        if (accent.Length > 0 && !AccentPattern().IsMatch(accent))
        {
            throw new InvalidDataException("The plugin accent must be #RRGGBB.");
        }

        var editorContribution = language.Length > 0 || snippet.Length > 0;
        if (editorContribution != (extension.Length > 0) || (extension.Length > 0 && !ExtensionPattern().IsMatch(extension)))
        {
            throw new InvalidDataException("Editor contributions require a simple file extension.");
        }

        if (panel.Length == 0 && accent.Length == 0 && !editorContribution)
        {
            throw new InvalidDataException("The plugin must declare a contribution.");
        }
    }

    /// <summary>Matches publisher-qualified lowercase identifier segments.</summary>
    /// <returns>The identifier pattern.</returns>
    [GeneratedRegex("\\A[a-z][a-z0-9]*(?:-[a-z0-9]+)*(?:\\.[a-z][a-z0-9]*(?:-[a-z0-9]+)*)+\\z", RegexOptions.None, 1000)]
    private static partial Regex IdPattern();

    /// <summary>Matches a lowercase publisher slug.</summary>
    /// <returns>The publisher pattern.</returns>
    [GeneratedRegex("\\A[a-z][a-z0-9]*(?:-[a-z0-9]+)*\\z", RegexOptions.None, 1000)]
    private static partial Regex AuthorPattern();

    /// <summary>Matches three canonical version numbers.</summary>
    /// <returns>The version pattern.</returns>
    [GeneratedRegex("\\A(?:0|[1-9][0-9]*)\\.(?:0|[1-9][0-9]*)\\.(?:0|[1-9][0-9]*)\\z", RegexOptions.None, 1000)]
    private static partial Regex VersionPattern();

    /// <summary>Matches a hexadecimal RGB accent.</summary>
    /// <returns>The accent pattern.</returns>
    [GeneratedRegex("\\A#[0-9A-Fa-f]{6}\\z", RegexOptions.None, 1000)]
    private static partial Regex AccentPattern();

    /// <summary>Matches a simple lowercase file extension.</summary>
    /// <returns>The extension pattern.</returns>
    [GeneratedRegex("\\A\\.[a-z][a-z0-9]{0,15}\\z", RegexOptions.None, 1000)]
    private static partial Regex ExtensionPattern();
}
