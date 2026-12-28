// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.App.Services.Reporting;

/// <summary>Imports a local observation array with bounded memory and native JSON metadata.</summary>
internal static class FleetQuotaImport
{
    /// <summary>The maximum local file size.</summary>
    internal const int MaximumBytes = 1024 * 1024;

    /// <summary>The maximum number of observations.</summary>
    internal const int MaximumSamples = 4096;

    /// <summary>Reads observations without exposing local file content in failures.</summary>
    /// <param name="path">The explicitly chosen local JSON file.</param>
    /// <returns>The accepted samples and a readable error.</returns>
    internal static FleetQuotaImportResult Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaximumBytes)
            {
                return new([], "Quota file exceeds 1 MiB.");
            }

            var bytes = new byte[MaximumBytes + 1];
            var length = ReadBounded(stream, bytes);

            if (length > MaximumBytes)
            {
                return new([], "Quota file exceeds 1 MiB.");
            }

            var samples = JsonSerializer.Deserialize(bytes.AsSpan(0, length), FleetQuotaJsonContext.Default.QuotaSampleArray);
            return Validate(samples);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            return new([], "Quota file could not be read. Choose a valid local JSON observation array.");
        }
    }

    /// <summary>Reads at most the provided buffer, including the oversize sentinel byte.</summary>
    /// <param name="stream">The local stream.</param>
    /// <param name="bytes">The bounded destination.</param>
    /// <returns>The number of bytes read.</returns>
    private static int ReadBounded(FileStream stream, byte[] bytes)
    {
        var length = 0;
        while (length < bytes.Length)
        {
            var read = stream.Read(bytes.AsSpan(length));
            if (read == 0)
            {
                break;
            }

            length += read;
        }

        return length;
    }

    /// <summary>Accepts only an entirely valid bounded observation array.</summary>
    /// <param name="samples">The parsed observations.</param>
    /// <returns>The import outcome.</returns>
    private static FleetQuotaImportResult Validate(QuotaSample[]? samples) =>
        samples is null || samples.Length > MaximumSamples || Array.Exists(samples, static sample => sample is null || !FleetQuota.IsValid(sample))
            ? new([], "Quota file contains invalid observations or too many samples.")
            : new(samples, string.Empty);
}
