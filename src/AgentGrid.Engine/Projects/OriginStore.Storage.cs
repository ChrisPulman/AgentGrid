// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Projects;

/// <summary>Serializes local attribution writers and rejects redirected storage paths.</summary>
internal static partial class OriginStore
{
    /// <summary>How many attempts are made before reporting a busy ledger.</summary>
    private const int Attempts = 200;

    /// <summary>The problem with an event path that does not identify one checkout file.</summary>
    private const string AmbiguousPath = "The attribution observation has an ambiguous file path.";

    /// <summary>How long to wait between competing attribution writers.</summary>
    private static readonly TimeSpan _retry = TimeSpan.FromMilliseconds(25);

    /// <summary>Derives a local owner path from a canonical checkout path.</summary>
    /// <param name="root">The existing checkout.</param>
    /// <returns>The ledger outside the checkout.</returns>
    /// <exception cref="InvalidOperationException">The checkout is missing or contains owner storage.</exception>
    internal static string Location(string root)
    {
        var project = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!Directory.Exists(project))
        {
            throw new InvalidOperationException("Choose an existing checkout for attribution.");
        }

        var directory = new DirectoryInfo(project);
        project = directory.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? project;
        var owner = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var folder = Path.Combine(owner, "AgentGrid", "Attribution");
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (folder.StartsWith(project + Path.DirectorySeparatorChar, comparison) || folder.Equals(project, comparison))
        {
            throw new InvalidOperationException("Attribution owner storage must be outside the checkout.");
        }

        NoLink(Path.Combine(owner, "AgentGrid"));
        NoLink(folder);
        PrivateFile.CreateFolder(folder);
        if (OperatingSystem.IsWindows())
        {
            project = project.ToUpperInvariant();
        }

        return Path.Combine(folder, $"{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(project)))}.json");
    }

    /// <summary>Acquires the same exclusive owner lease across processes.</summary>
    /// <param name="file">The ledger path.</param>
    /// <param name="token">Stops waiting.</param>
    /// <returns>The lease retained throughout each operation.</returns>
    /// <exception cref="IOException">Another process retains the lease beyond the retry limit.</exception>
    private static async Task<FileStream> AcquireAsync(string file, CancellationToken token)
    {
        var path = $"{file}.lock";
        var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            token.ThrowIfCancellationRequested();
            NoLink(path);
            try
            {
                return new(path, options);
            }
            catch (IOException) when (attempt < Attempts - 1)
            {
                await Task.Delay(_retry, token).ConfigureAwait(false);
            }
        }

        throw new IOException("The attribution ledger is busy.");
    }

    /// <summary>Rejects symbolic links and junctions at private storage entries.</summary>
    /// <param name="path">The owner entry.</param>
    /// <exception cref="IOException">An entry redirects storage.</exception>
    private static void NoLink(string path)
    {
        var entry = new FileInfo(path);
        if (entry.LinkTarget is not null || (Path.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
        {
            throw new IOException("Attribution storage cannot use linked entries.");
        }
    }

    /// <summary>Bounds metadata and rejects ambiguous checkout paths.</summary>
    /// <param name="entry">One local observation.</param>
    /// <exception cref="InvalidDataException">An event is invalid.</exception>
    private static void Validate(OriginEvent entry)
    {
        const int maximumPath = 4096;
        const int maximumIdentity = 128;
        const int maximumWorker = 512;
        if (entry is null || string.IsNullOrEmpty(entry.Path) || entry.Path.Length > maximumPath)
        {
            throw new InvalidDataException("The attribution observation exceeds its metadata limits.");
        }

        RequireIdentity(entry.Before, maximumIdentity);
        RequireIdentity(entry.After, maximumIdentity);
        RequireIdentity(entry.Head, maximumIdentity);
        RequireIdentity(entry.Worker, maximumWorker);
        RequirePath(entry.Path);
    }

    /// <summary>Rejects file path traversal and ambiguous separators.</summary>
    /// <param name="path">The repository relative path.</param>
    /// <exception cref="InvalidDataException">The path is ambiguous.</exception>
    private static void RequirePath(string path)
    {
        if (Path.IsPathRooted(path) || path.Contains('\\', StringComparison.Ordinal))
        {
            throw new InvalidDataException(AmbiguousPath);
        }

        foreach (var part in path.Split('/'))
        {
            if (part is "" or "." or ".." || part.Equals(".git", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(AmbiguousPath);
            }
        }

        foreach (var character in path)
        {
            if (char.IsControl(character))
            {
                throw new InvalidDataException(AmbiguousPath);
            }
        }
    }

    /// <summary>Bounds a fingerprint or display identity without collecting file contents.</summary>
    /// <param name="value">The metadata field.</param>
    /// <param name="limit">Its maximum retained length.</param>
    /// <exception cref="InvalidDataException">The field is missing or too large.</exception>
    private static void RequireIdentity(string value, int limit)
    {
        if (value is null || value.Length > limit)
        {
            throw new InvalidDataException("The attribution observation exceeds its metadata limits.");
        }
    }
}
