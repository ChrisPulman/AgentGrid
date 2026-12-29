// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace AgentGrid.App.Services.Teams;

/// <summary>Builds a Teams bot app package without cloud access or credentials.</summary>
internal static class TeamsPackage
{
    /// <summary>The color icon width and height.</summary>
    private const int ColorSize = 192;

    /// <summary>The outline icon width and height.</summary>
    private const int OutlineSize = 32;

    /// <summary>The PNG header length.</summary>
    private const int HeaderLength = 24;

    /// <summary>The PNG signature length.</summary>
    private const int SignatureLength = 8;

    /// <summary>The PNG chunk type position.</summary>
    private const int ChunkTypeOffset = 12;

    /// <summary>The PNG width position.</summary>
    private const int WidthOffset = 16;

    /// <summary>The PNG height position.</summary>
    private const int HeightOffset = 20;

    /// <summary>The PNG integer width.</summary>
    private const int IntegerLength = 4;

    /// <summary>Creates a ZIP with the bot manifest and embedded default icons.</summary>
    /// <param name="appId">The Entra bot application ID.</param>
    /// <param name="website">The deployment website HTTPS URL.</param>
    /// <param name="privacy">The published privacy HTTPS URL.</param>
    /// <param name="terms">The published terms HTTPS URL.</param>
    /// <returns>The complete ZIP package bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static byte[] Build(Guid appId, string website, string privacy, string terms) =>
        Build(appId, website, privacy, terms, ReadIcon("color"), ReadIcon("outline"));

    /// <summary>Creates a ZIP with explicitly provided PNG icons.</summary>
    /// <param name="appId">The Entra bot application ID.</param>
    /// <param name="website">The deployment website HTTPS URL.</param>
    /// <param name="privacy">The published privacy HTTPS URL.</param>
    /// <param name="terms">The published terms HTTPS URL.</param>
    /// <param name="color">The color PNG bytes.</param>
    /// <param name="outline">The outline PNG bytes.</param>
    /// <returns>The complete ZIP package bytes.</returns>
    /// <exception cref="ArgumentException">The bot application identity is empty.</exception>
    internal static byte[] Build(Guid appId, string website, string privacy, string terms, byte[] color, byte[] outline)
    {
        if (appId == Guid.Empty)
        {
            throw new ArgumentException("Bot app ID must be a nonempty Entra application GUID.", nameof(appId));
        }

        ValidateUrl(website);
        ValidateUrl(privacy);
        ValidateUrl(terms);
        CheckPng(color, ColorSize);
        CheckPng(outline, OutlineSize);
        var botId = appId.ToString();
        var encodedWebsite = JsonEncodedText.Encode(website).ToString();
        var encodedPrivacy = JsonEncodedText.Encode(privacy).ToString();
        var encodedTerms = JsonEncodedText.Encode(terms).ToString();
        var json = $$"""
        {
          "$schema": "https://developer.microsoft.com/json-schemas/teams/v1.25/MicrosoftTeams.schema.json",
          "manifestVersion": "1.25",
          "version": "1.0.0",
          "id": "{{botId}}",
          "developer": { "name": "AgentGrid", "websiteUrl": "{{encodedWebsite}}", "privacyUrl": "{{encodedPrivacy}}", "termsOfUseUrl": "{{encodedTerms}}" },
          "name": { "short": "AgentGrid", "full": "AgentGrid remote task control" },
          "description": { "short": "Control approved AgentGrid projects from Teams.",
            "full": "Start and steer tasks, inspect workers and review permission requests on an authorized AgentGrid Master." },
          "icons": { "color": "color.png", "outline": "outline.png" },
          "accentColor": "#172A3A",
          "bots": [{ "botId": "{{botId}}", "scopes": ["personal", "team"], "supportsFiles": false, "isNotificationOnly": false,
            "commandLists": [{ "scopes": ["personal", "team"], "commands": [
              { "title": "help", "description": "Show AgentGrid commands" },
              { "title": "projects", "description": "List projects you may access" },
              { "title": "status", "description": "Show the current task status" },
              { "title": "workers", "description": "Show the current worker lanes" }
            ] }]
          }],
          "validDomains": []
        }
        """;

        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
            {
                writer.Write(json);
            }

            using (var entry = zip.CreateEntry("color.png").Open())
            {
                entry.Write(color);
            }

            using var outlineEntry = zip.CreateEntry("outline.png").Open();
            outlineEntry.Write(outline);
        }

        return output.ToArray();
    }

    /// <summary>Reads a bundled icon from this implementation's assembly.</summary>
    /// <param name="name">The icon name without extension.</param>
    /// <returns>The PNG bytes.</returns>
    /// <exception cref="InvalidOperationException">The bundled icon resource is missing.</exception>
    private static byte[] ReadIcon(string name)
    {
        using var input = typeof(TeamsPackage).Assembly.GetManifestResourceStream($"AgentGrid.Teams.{name}.png")
            ?? throw new InvalidOperationException("The Teams package icon resource is missing.");
        using var output = new MemoryStream();
        input.CopyTo(output);
        return output.ToArray();
    }

    /// <summary>Validates a published deployment URL.</summary>
    /// <param name="value">The URL to validate.</param>
    /// <exception cref="ArgumentException">The URL is not an absolute credential-free HTTPS address.</exception>
    private static void ValidateUrl(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new ArgumentException("Website, privacy and terms URLs must be absolute HTTPS URLs without credentials.", nameof(value));
        }
    }

    /// <summary>Validates the PNG header and required dimensions.</summary>
    /// <param name="bytes">The icon bytes.</param>
    /// <param name="size">The required square dimension.</param>
    /// <exception cref="ArgumentException">The icon header or dimensions are invalid.</exception>
    private static void CheckPng(byte[] bytes, int size)
    {
        using var stream = new MemoryStream(bytes);
        Span<byte> header = stackalloc byte[HeaderLength];
        stream.ReadExactly(header);
        var signature = Convert.FromHexString("89504E470D0A1A0A");
        if (!CryptographicOperations.FixedTimeEquals(header[..SignatureLength], signature) || !header.Slice(ChunkTypeOffset, IntegerLength).SequenceEqual("IHDR"u8)
            || BinaryPrimitives.ReadInt32BigEndian(header.Slice(WidthOffset, IntegerLength)) != size
            || BinaryPrimitives.ReadInt32BigEndian(header.Slice(HeightOffset, IntegerLength)) != size)
        {
            throw new ArgumentException($"Icon must be a {size}x{size} PNG.", nameof(bytes));
        }
    }
}
