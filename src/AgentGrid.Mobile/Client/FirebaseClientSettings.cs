// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.Mobile.Client;

/// <summary>Imports only the Android client fields needed by the Firebase SDK.</summary>
internal static class FirebaseClientSettings
{
    /// <summary>Maximum size of a client configuration file.</summary>
    private const int Limit = 256 * 1024;

    /// <summary>Private app storage file, separate from the encrypted Master registrations.</summary>
    private const string FileName = "firebase-client.json";

    /// <summary>Chooses the matching Android client from a standard Google configuration.</summary>
    /// <param name="input">The user-selected stream.</param>
    /// <param name="folder">The app's private no-backup folder.</param>
    /// <param name="token">Cancels an incomplete read.</param>
    /// <returns>The project ID, or an empty string for a rejected file.</returns>
    internal static async Task<string> ImportAsync(Stream input, string folder, CancellationToken token)
    {
        var bytes = new byte[Limit + 1];
        var size = await input.ReadAtLeastAsync(bytes, bytes.Length, false, token).ConfigureAwait(false);
        if (size > Limit)
        {
            return string.Empty;
        }

        using var document = JsonDocument.Parse(bytes.AsMemory(0, size));
        var root = document.RootElement;
        if (root.TryGetProperty("private_key", out _) || root.TryGetProperty("type", out _) || !root.TryGetProperty("client", out var clients))
        {
            return string.Empty;
        }

        var info = root.GetProperty("project_info");
        var project = Value(info, "project_id");
        var sender = Value(info, "project_number");
        foreach (var client in clients.EnumerateArray())
        {
            var app = client.GetProperty("client_info");
            if (!app.TryGetProperty("android_client_info", out var android) || Value(android, "package_name") != "com.chrispulman.agentgrid")
            {
                continue;
            }

            var id = Value(app, "mobilesdk_app_id");
            var keys = client.GetProperty("api_key");
            if (!id.StartsWith($"1:{sender}:android:", StringComparison.Ordinal) || keys.GetArrayLength() == 0)
            {
                return string.Empty;
            }

            var key = Value(keys[0], "current_key");
            token.ThrowIfCancellationRequested();
            Save(folder, project, sender, id, key);
            return project;
        }

        return string.Empty;
    }

    /// <summary>Opens the validated client fields when present.</summary>
    /// <param name="folder">App-private configuration directory.</param>
    /// <returns>A caller-owned stream, or null to use packaged options.</returns>
    internal static Stream? Open(string folder)
    {
        var path = Path.Combine(folder, FileName);
        return File.Exists(path) ? File.OpenRead(path) : null;
    }

    /// <summary>Reads a required nonempty client field.</summary>
    /// <param name="item">Containing object.</param>
    /// <param name="name">Field name.</param>
    /// <returns>The field.</returns>
    /// <exception cref="InvalidDataException">The required field is blank or malformed.</exception>
    private static string Value(JsonElement item, string name)
    {
        const int maximumLength = 256;
        var value = item.GetProperty(name).GetString();
        return string.IsNullOrWhiteSpace(value) || value.Length > maximumLength || value.Contains(' ', StringComparison.Ordinal)
            ? throw new InvalidDataException("Invalid Firebase client field.")
            : value;
    }

    /// <summary>Replaces the four public client options without retaining the original file.</summary>
    /// <param name="folder">Private phone directory.</param>
    /// <param name="project">Project ID.</param>
    /// <param name="sender">Project number.</param>
    /// <param name="id">Android application ID.</param>
    /// <param name="key">Client API key.</param>
    private static void Save(string folder, string project, string sender, string id, string key)
    {
        var path = Path.Combine(folder, FileName);
        var temp = $"{path}.new";
        try
        {
            using (var output = File.Create(temp))
            using (var writer = new Utf8JsonWriter(output))
            {
                writer.WriteStartObject();
                writer.WriteString("projectId", project);
                writer.WriteString("senderId", sender);
                writer.WriteString("applicationId", id);
                writer.WriteString("apiKey", key);
                writer.WriteEndObject();
            }

            File.Move(temp, path, true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
