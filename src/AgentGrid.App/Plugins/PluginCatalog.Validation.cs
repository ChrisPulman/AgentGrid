// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.App.Plugins;

/// <summary>Strict catalog field validation.</summary>
internal sealed partial record PluginCatalog
{
    /// <summary>The identifier field name.</summary>
    private const string IdField = "id";

    /// <summary>The URL field name.</summary>
    private const string UrlField = "url";

    /// <summary>The author field name.</summary>
    private const string AuthorField = "author";

    /// <summary>The commit field name.</summary>
    private const string CommitField = "commit";

    /// <summary>The digest field name.</summary>
    private const string DigestField = "sha256";

    /// <summary>The maximum identifier length.</summary>
    private const int MaximumId = 128;

    /// <summary>The maximum author length.</summary>
    private const int MaximumAuthor = 120;

    /// <summary>The maximum source URL length.</summary>
    private const int MaximumUrl = 2_048;

    /// <summary>The complete SHA-1 commit length.</summary>
    private const int CommitLength = 40;

    /// <summary>The number of required entry fields.</summary>
    private const int FieldCount = 5;

    /// <summary>Reads one entry with exactly the supported fields.</summary>
    /// <param name="item">The candidate catalog object.</param>
    /// <returns>The validated source pin.</returns>
    /// <exception cref="InvalidDataException">The catalog object has invalid fields.</exception>
    private static PluginCatalog ReadEntry(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Each plugin catalog entry must be an object.");
        }

        Dictionary<string, string> fields = [with(StringComparer.Ordinal)];
        foreach (var property in item.EnumerateObject())
        {
            if (!IsField(property) || !fields.TryAdd(property.Name, property.Value.GetString()!))
            {
                throw new InvalidDataException("A plugin catalog entry contains an unknown, repeated or non-text field.");
            }
        }

        if (!AreFieldsValid(fields))
        {
            throw new InvalidDataException("A plugin catalog entry has missing or invalid source pins.");
        }

        return new(fields[IdField], fields[AuthorField], fields[UrlField], fields[CommitField], fields[DigestField]);
    }

    /// <summary>Checks the exact field names and JSON value kinds.</summary>
    /// <param name="property">The candidate property.</param>
    /// <returns>Whether the property is supported text.</returns>
    private static bool IsField(JsonProperty property) => property.Name is IdField or AuthorField or UrlField or CommitField or DigestField
        && property.Value.ValueKind == JsonValueKind.String;

    /// <summary>Checks the complete required field set.</summary>
    /// <param name="fields">The collected unique fields.</param>
    /// <returns>Whether all source pin values are valid.</returns>
    private static bool AreFieldsValid(Dictionary<string, string> fields) => fields.Count == FieldCount
        && IsText(fields[IdField], MaximumId) && IsText(fields[AuthorField], MaximumAuthor)
        && IsUrl(fields[UrlField]) && IsHex(fields[CommitField], CommitLength) && IsHex(fields[DigestField], DigestLength);

    /// <summary>Checks bounded identity text without invisible control characters.</summary>
    /// <param name="text">The identity text.</param>
    /// <param name="maximum">The maximum length.</param>
    /// <returns>Whether the text is suitable for a curated identity.</returns>
    private static bool IsText(string text, int maximum) => !string.IsNullOrWhiteSpace(text) && text.Length <= maximum
        && string.Equals(text, text.Trim(), StringComparison.Ordinal) && HasCharacters(text, char.IsControl, false);

    /// <summary>Checks a complete hexadecimal identifier.</summary>
    /// <param name="text">The hexadecimal text.</param>
    /// <param name="length">The required length.</param>
    /// <returns>Whether every character is hexadecimal.</returns>
    private static bool IsHex(string text, int length) => text is not null && text.Length == length && HasCharacters(text, Uri.IsHexDigit, true);

    /// <summary>Checks a credential-free HTTPS repository URL.</summary>
    /// <param name="text">The source URL.</param>
    /// <returns>Whether the URL is suitable for a curated source.</returns>
    private static bool IsUrl(string text) => IsText(text, MaximumUrl) && HasCharacters(text, char.IsWhiteSpace, false)
        && !text.Contains('\\') && Uri.TryCreate(text, UriKind.Absolute, out var uri)
        && IsSourceUri(uri) && !text.Contains('?') && !text.Contains('#');

    /// <summary>Checks parsed source URI components.</summary>
    /// <param name="uri">The absolute source URI.</param>
    /// <returns>Whether only HTTPS source components are present.</returns>
    private static bool IsSourceUri(Uri uri) => uri.Scheme == Uri.UriSchemeHttps && uri.Host.Length > 0 && uri.UserInfo.Length == 0
        && uri.Query.Length == 0 && uri.Fragment.Length == 0;

    /// <summary>Checks character predicates without iterator allocation.</summary>
    /// <param name="text">The text to inspect.</param>
    /// <param name="predicate">The character condition.</param>
    /// <param name="expected">The expected condition result for every character.</param>
    /// <returns>Whether all characters meet the expected result.</returns>
    private static bool HasCharacters(string text, Func<char, bool> predicate, bool expected)
    {
        foreach (var character in text)
        {
            if (predicate(character) != expected)
            {
                return false;
            }
        }

        return true;
    }
}
