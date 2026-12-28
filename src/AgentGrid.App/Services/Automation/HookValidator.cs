// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AgentGrid.App.Services.Automation;

/// <summary>Authenticates and validates supported GitHub event envelopes.</summary>
internal static partial class HookValidator
{
    /// <summary>The maximum accepted payload length.</summary>
    internal const int MaxBytes = 262_144;

    /// <summary>The maximum nesting depth of signed JSON.</summary>
    private const int JsonDepth = 32;

    /// <summary>The length of a GitHub SHA1 commit identity.</summary>
    private const int CommitLength = 40;

    /// <summary>The maximum repository owner length.</summary>
    private const int OwnerLength = 39;

    /// <summary>The maximum repository name length.</summary>
    private const int RepositoryLength = 100;

    /// <summary>The maximum action length.</summary>
    private const int ActionLength = 64;

    /// <summary>The maximum check name length.</summary>
    private const int CheckLength = 256;

    /// <summary>The maximum check state length.</summary>
    private const int StateLength = 32;

    /// <summary>The signed issue object property.</summary>
    private const string IssueField = "issue";

    /// <summary>The signed pull request object property.</summary>
    private const string PullRequestField = "pull_request";

    /// <summary>The signed check run object property.</summary>
    private const string CheckRunField = "check_run";

    /// <summary>The completed check state.</summary>
    private const string Completed = "completed";

    /// <summary>The generic authentication failure message.</summary>
    private const string SignatureError = "Webhook signature is invalid.";

    /// <summary>Authenticates the original bytes before inspecting JSON.</summary>
    /// <param name="request">The delivery.</param>
    /// <param name="secret">The configured signing secret.</param>
    /// <returns>Validated event fields.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="UnauthorizedAccessException">The signature is absent or invalid.</exception>
    /// <exception cref="InvalidDataException">The event is unsupported or malformed.</exception>
    internal static HookData Read(HookRequest request, string secret)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Body is null || request.Body.Length is 0 or > MaxBytes)
        {
            throw new InvalidDataException("Webhook payload exceeds the permitted bounds.");
        }

        Authenticate(request, secret);
        if (!Guid.TryParseExact(request.Delivery, "D", out var delivery) || delivery == Guid.Empty || request.RouteId == Guid.Empty)
        {
            throw new InvalidDataException("Webhook route or delivery identity is invalid.");
        }

        try
        {
            using var document = JsonDocument.Parse(request.Body, new JsonDocumentOptions { MaxDepth = JsonDepth });
            var root = document.RootElement;
            ValidateNames(root);
            var repository = Text(Object(root, "repository"), "full_name", OwnerLength + RepositoryLength + 1);
            ValidateRepository(repository);
            var action = Text(root, "action", ActionLength);

            var data = ReadEvent(root, request.Event, repository, action);
            return data with { Digest = Convert.ToHexStringLower(SHA256.HashData(request.Body)) };
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Webhook JSON is invalid.", exception);
        }
    }

    /// <summary>Checks the exact signed bytes with a constant-time MAC comparison.</summary>
    /// <param name="request">The delivery.</param>
    /// <param name="secret">The configured secret.</param>
    /// <exception cref="UnauthorizedAccessException">The MAC is invalid.</exception>
    private static void Authenticate(HookRequest request, string secret)
    {
        const string prefix = "sha256=";
        const int digestBytes = 32;
        const int hexCharactersPerByte = 2;
        if (string.IsNullOrEmpty(secret) || request.Signature is null
            || request.Signature.Length != prefix.Length + (digestBytes * hexCharactersPerByte)
            || !request.Signature.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException(SignatureError);
        }

        byte[] supplied;
        try
        {
            supplied = Convert.FromHexString(request.Signature.AsSpan(prefix.Length));
        }
        catch (FormatException exception)
        {
            throw new UnauthorizedAccessException(SignatureError, exception);
        }

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), request.Body);
        if (!CryptographicOperations.FixedTimeEquals(expected, supplied))
        {
            throw new UnauthorizedAccessException(SignatureError);
        }
    }

    /// <summary>Reads a complete hexadecimal commit identity.</summary>
    /// <param name="parent">The containing signed object.</param>
    /// <param name="name">The commit property name.</param>
    /// <returns>The validated commit.</returns>
    /// <exception cref="InvalidDataException">The commit identity is invalid.</exception>
    private static string ReadCommit(JsonElement parent, string name)
    {
        var commit = Text(parent, name, CommitLength);
        if (commit.Length != CommitLength)
        {
            throw new InvalidDataException("Commit length is invalid.");
        }

        foreach (var character in commit)
        {
            if (!char.IsAsciiHexDigit(character))
            {
                throw new InvalidDataException("Commit encoding is invalid.");
            }
        }

        return commit;
    }

    /// <summary>Checks GitHub repository owner and name syntax.</summary>
    /// <param name="repository">The signed full repository name.</param>
    /// <exception cref="InvalidDataException">The repository identity is invalid.</exception>
    private static void ValidateRepository(string repository)
    {
        var parts = repository.Split('/');
        const int componentCount = 2;
        if (parts.Length != componentCount || parts[0].Length is 0 or > OwnerLength || parts[1].Length is 0 or > RepositoryLength)
        {
            throw new InvalidDataException("Repository full name is invalid.");
        }

        if (parts[1] is "." or "..")
        {
            throw new InvalidDataException("Repository component is invalid.");
        }

        ValidateOwner(parts[0]);
        ValidateRepositoryPart(parts[0], false);
        ValidateRepositoryPart(parts[1], true);
    }

    /// <summary>Checks GitHub owner hyphen placement.</summary>
    /// <param name="owner">The nonempty repository owner.</param>
    /// <exception cref="InvalidDataException">The owner has invalid hyphen placement.</exception>
    private static void ValidateOwner(string owner)
    {
        if (owner[0] == '-' || owner[^1] == '-' || owner.Contains("--", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Repository owner is invalid.");
        }
    }

    /// <summary>Checks characters in an owner or repository name.</summary>
    /// <param name="value">The repository component.</param>
    /// <param name="allowPunctuation">Whether underscores and periods are permitted.</param>
    /// <exception cref="InvalidDataException">The component has an invalid character.</exception>
    private static void ValidateRepositoryPart(string value, bool allowPunctuation)
    {
        foreach (var character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '-' && !(allowPunctuation && character is '_' or '.'))
            {
                throw new InvalidDataException("Repository character is invalid.");
            }
        }
    }

    /// <summary>Reads a required signed JSON object.</summary>
    /// <param name="parent">Its containing object.</param>
    /// <param name="name">The property name.</param>
    /// <returns>The object.</returns>
    /// <exception cref="InvalidDataException">The required object is missing.</exception>
    private static JsonElement Object(JsonElement parent, string name)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("A required webhook object is missing.");
        }

        return value;
    }

    /// <summary>Reads a bounded signed string without control characters.</summary>
    /// <param name="parent">Its containing object.</param>
    /// <param name="name">The property name.</param>
    /// <param name="maximum">The maximum length.</param>
    /// <returns>The validated string.</returns>
    /// <exception cref="InvalidDataException">The string is invalid.</exception>
    private static string Text(JsonElement parent, string name, int maximum)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException("A required webhook string is missing.");
        }

        var text = value.GetString()!;
        if (string.IsNullOrWhiteSpace(text) || text.Length > maximum)
        {
            throw new InvalidDataException("A webhook string is invalid.");
        }

        foreach (var character in text)
        {
            if (char.IsControl(character))
            {
                throw new InvalidDataException("A webhook string contains control characters.");
            }
        }

        return text;
    }

    /// <summary>Reads a positive integer issue or pull request number.</summary>
    /// <param name="parent">Its containing object.</param>
    /// <returns>The issue number.</returns>
    /// <exception cref="InvalidDataException">The number is invalid.</exception>
    private static int Number(JsonElement parent)
    {
        if (!parent.TryGetProperty("number", out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number) || number <= 0)
        {
            throw new InvalidDataException("Webhook number is invalid.");
        }

        return number;
    }

    /// <summary>Rejects event objects inconsistent with the selected event type.</summary>
    /// <param name="parent">The signed object.</param>
    /// <param name="first">The first forbidden property.</param>
    /// <param name="second">The second forbidden property.</param>
    /// <exception cref="InvalidDataException">The payload has a mismatched event object.</exception>
    private static void Reject(JsonElement parent, string first, string second)
    {
        if (parent.TryGetProperty(first, out _) || parent.TryGetProperty(second, out _))
        {
            throw new InvalidDataException("Webhook event does not match its signed payload.");
        }
    }

    /// <summary>Rejects duplicate decoded property names at any JSON depth.</summary>
    /// <param name="element">The signed JSON element.</param>
    /// <exception cref="InvalidDataException">The JSON contains duplicate fields.</exception>
    private static void ValidateNames(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    throw new InvalidDataException("Duplicate JSON fields are not permitted.");
                }

                ValidateNames(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray())
            {
                ValidateNames(child);
            }
        }
    }
}
