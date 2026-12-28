// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO.Compression;
using System.Text;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services.Diagnostics;

/// <summary>Builds a local evidence archive from the exact approved preview.</summary>
internal static class DiagnosticBundle
{
    /// <summary>Maximum preview payload in bytes.</summary>
    private const int Limit = 262_144;

    /// <summary>Creates an owner-only local archive without replacing existing data.</summary>
    /// <param name="path">New ZIP path.</param>
    /// <param name="evidence">Approved health and timing summary.</param>
    /// <exception cref="InvalidDataException">The evidence is outside the export bounds.</exception>
    /// <exception cref="IOException">The destination already exists.</exception>
    internal static void Write(string path, string evidence)
    {
        if (string.IsNullOrWhiteSpace(evidence) || Encoding.UTF8.GetByteCount(evidence) > Limit || !path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Select a ZIP file for a report of at most 256 KiB.");
        }

        using var data = new MemoryStream();
        using (var archive = new ZipArchive(data, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("diagnostics.txt", CompressionLevel.Fastest);
            using var output = entry.Open();
            output.Write(Encoding.UTF8.GetBytes(evidence));
        }

        if (!PrivateFile.TryCreate(path, data.ToArray()))
        {
            throw new IOException("The diagnostic destination already exists.");
        }
    }
}
