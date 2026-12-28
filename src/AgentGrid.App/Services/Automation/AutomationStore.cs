// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services.Automation;

/// <summary>Atomically stores route credentials and replay history in the private Master folder.</summary>
internal sealed class AutomationStore
{
    /// <summary>Private file.</summary>
    internal const string FileName = "automation.json";

    /// <summary>Fail closed before exhausting storage.</summary>
    private const int MaxBytes = 16 * 1024 * 1024;

    /// <summary>Serializes operations in this process.</summary>
    private static readonly Lock _gate = new();

    /// <summary>Private file path.</summary>
    private readonly string _file;

    /// <summary>Initializes a new instance of the <see cref="AutomationStore"/> class.</summary>
    /// <param name="folder">Private profile.</param>
    internal AutomationStore(string folder)
    {
        var root = StoragePath.FullName(folder);
        _file = Path.Combine(root, FileName);
        Check(_file);
        PrivateFile.CreateFolder(root);
    }

    /// <summary>Reads one committed revision.</summary>
    /// <returns>Routes and deliveries.</returns>
    /// <exception cref="IOException">The file is damaged.</exception>
    internal AutomationJournal Load()
    {
        Check(_file);
        try
        {
            using var file = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length is 0 or > MaxBytes)
            {
                throw new IOException("Automation history is empty or exceeds 16 MiB.");
            }

            var data = JsonSerializer.Deserialize(file, AutomationJson.Default.AutomationJournal);
            if (data is null || data.Revision == Guid.Empty || Array.Exists(data.Routes, static item => item is null)
                || Array.Exists(data.Deliveries, static item => item is null))
            {
                throw new IOException("Invalid automation history.");
            }

            return data;
        }
        catch (FileNotFoundException)
        {
            return new(Guid.Empty, [], []);
        }
        catch (JsonException error)
        {
            throw new IOException("Automation history could not be decoded.", error);
        }
    }

    /// <summary>Refuses to replace any newer revision.</summary>
    /// <param name="prior">Loaded revision.</param>
    /// <param name="snapshot">Replacement revision.</param>
    /// <exception cref="IOException">Storage is full or another Master saved first.</exception>
    internal void Save(Guid prior, AutomationJournal snapshot)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, AutomationJson.Default.AutomationJournal);
        if (bytes.Length > MaxBytes)
        {
            throw new IOException("Automation history reached its 16 MiB limit. Preserve the journal before rotating credentials.");
        }

        lock (_gate)
        {
            var path = $"{_file}.lock";
            Check(path);
            using var lease = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            if (Load().Revision != prior)
            {
                throw new IOException("Automation changed in another Master. Restart this Master to reload the saved routes.");
            }

            PrivateFile.Write(_file, bytes);
        }
    }

    /// <summary>Rejects redirected journal paths.</summary>
    /// <param name="path">Journal or lock.</param>
    /// <exception cref="IOException">A path component redirects access.</exception>
    private static void Check(string path)
    {
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            if (new FileInfo(current).LinkTarget is not null || (Path.Exists(current) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0))
            {
                throw new IOException("Automation storage cannot use linked folders or files.");
            }
        }
    }
}
