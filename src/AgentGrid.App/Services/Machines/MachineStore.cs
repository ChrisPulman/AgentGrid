// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services.Machines;

/// <summary>Stores owned machine identifiers before any paid side effect.</summary>
internal sealed class MachineStore
{
    /// <summary>Private ownership journal name.</summary>
    internal const string FileName = "machines.json";

    /// <summary>Maximum retained journal size.</summary>
    private const int MaximumBytes = 4 * 1024 * 1024;

    /// <summary>Coordinates local journal writers.</summary>
    private static readonly Lock _gate = new();

    /// <summary>Private journal path.</summary>
    private readonly string _path;

    /// <summary>Last observed save revision.</summary>
    private Guid _revision;

    /// <summary>Initializes a new instance of the <see cref="MachineStore"/> class.</summary>
    /// <param name="folder">Private Master profile.</param>
    internal MachineStore(string folder)
    {
        _path = Path.Combine(StoragePath.FullName(folder), FileName);
        Check(_path);
        PrivateFile.CreateFolder(Path.GetDirectoryName(_path)!);
    }

    /// <summary>Reads ownership records and remembers their revision.</summary>
    /// <returns>The saved leases.</returns>
    /// <exception cref="IOException">The journal is invalid or redirected.</exception>
    internal MachineLease[] Load()
    {
        lock (_gate)
        {
            var journal = Read();
            _revision = journal.Revision;
            return journal.Leases;
        }
    }

    /// <summary>Commits one complete state only while its revision remains current.</summary>
    /// <param name="leases">Replacement ownership state.</param>
    /// <exception cref="IOException">Another process changed the journal or storage is invalid.</exception>
    internal void Save(MachineLease[] leases)
    {
        Validate(leases);
        var next = new MachineJournal(Guid.NewGuid(), leases);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(next, MachineJournalJson.Default.MachineJournal);
        if (bytes.Length > MaximumBytes)
        {
            throw new IOException("Machine history exceeds its storage limit. Preserve the journal before archiving completed leases.");
        }

        lock (_gate)
        {
            var path = $"{_path}.lock";
            Check(path);
            using var fileLock = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            if (Read().Revision != _revision)
            {
                throw new IOException("Machine history changed in another Master. Restart this Master to reload ownership records.");
            }

            PrivateFile.Write(_path, bytes);
            _revision = next.Revision;
        }
    }

    /// <summary>Rejects duplicate resources and incomplete ownership records.</summary>
    /// <param name="leases">Saved state.</param>
    /// <exception cref="IOException">A record cannot be safely recovered.</exception>
    private static void Validate(MachineLease[] leases)
    {
        HashSet<Guid> ids = [];
        foreach (var lease in leases)
        {
            if (lease is null || lease.Quote is null || lease.Id == Guid.Empty || lease.Id != lease.Quote.Id || !ids.Add(lease.Id)
                || !ValidLease(lease))
            {
                throw new IOException("Machine history contains invalid or duplicate ownership records.");
            }
        }
    }

    /// <summary>Checks complete immutable recovery data.</summary>
    /// <param name="lease">Saved ownership record.</param>
    /// <returns>Whether cleanup can safely interpret the record.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ValidLease(MachineLease lease) => MachineCoordinator.ValidQuote(lease.Quote) && lease.Deadline != default
        && lease.Status is not null && lease.Detail is not null && lease.Recovery is not null && lease.Outcome is not null && lease.Failure is not null && ValidStatus(lease.Status);

    /// <summary>Checks the finite lifecycle vocabulary.</summary>
    /// <param name="status">Saved phase.</param>
    /// <returns>Whether cleanup can interpret the record.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ValidStatus(string status) => status is MachineCoordinator.Provisioning or MachineCoordinator.Running or MachineCoordinator.Recovering
        or MachineCoordinator.Releasing or MachineCoordinator.CleanupNeeded or MachineCoordinator.Completed or MachineCoordinator.Cancelled
        or MachineCoordinator.Expired or MachineCoordinator.Failed or MachineCoordinator.Interrupted;

    /// <summary>Refuses journal paths that lead through symbolic links or junctions.</summary>
    /// <param name="path">Private journal or coordination file.</param>
    /// <exception cref="IOException">A path redirects to unrelated data.</exception>
    private static void Check(string path)
    {
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            if (new FileInfo(current).LinkTarget is not null || (Path.Exists(current) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0))
            {
                throw new IOException("Machine history must use ordinary private folders and files.");
            }
        }
    }

    /// <summary>Reads a private, bounded snapshot without changing the current revision.</summary>
    /// <returns>The journal or an empty initial state.</returns>
    /// <exception cref="IOException">The snapshot cannot be safely decoded.</exception>
    private MachineJournal Read()
    {
        Check(_path);
        try
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length is 0 or > MaximumBytes)
            {
                throw new IOException("Machine history is empty or exceeds its storage limit.");
            }

            var journal = JsonSerializer.Deserialize(stream, MachineJournalJson.Default.MachineJournal);
            if (journal is null || journal.Revision == Guid.Empty || journal.Leases is null)
            {
                throw new IOException("Machine history has invalid ownership data.");
            }

            Validate(journal.Leases);
            return journal;
        }
        catch (FileNotFoundException)
        {
            return new(Guid.Empty, []);
        }
        catch (JsonException error)
        {
            throw new IOException("Machine history could not be decoded.", error);
        }
    }

    /// <summary>Complete private revision.</summary>
    /// <param name="Revision">Optimistic concurrency token.</param>
    /// <param name="Leases">Owned resources and recovery state.</param>
    internal sealed record MachineJournal(Guid Revision, MachineLease[] Leases);
}
