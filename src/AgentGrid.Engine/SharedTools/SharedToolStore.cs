// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Previews;

namespace AgentGrid.Engine.SharedTools;

/// <summary>Atomically stores bounded project tool registrations and one prior version.</summary>
/// <param name="node">The existing private node directory.</param>
internal sealed partial class SharedToolStore(string node)
{
    /// <summary>Maximum encoded state size.</summary>
    private const int MaximumBytes = 256 * 1024;

    /// <summary>Maximum registrations in one scope.</summary>
    private const int MaximumItems = 32;

    /// <summary>Authenticated master hash character count.</summary>
    private const int HashLength = 64;

    /// <summary>Serializes in-process mutations before the file lock.</summary>
    private static readonly Lock _gate = new();

    /// <summary>Lists independent copies of current registrations.</summary>
    /// <param name="project">The project identifier.</param>
    /// <param name="owner">The authenticated master hash.</param>
    /// <returns>The current registrations.</returns>
    internal SharedTool[] List(Guid project, string owner)
    {
        var state = Read(PathFor(project, owner));
        var result = new SharedTool[state.Count];
        var index = 0;
        foreach (var entry in state.Values)
        {
            result[index] = Copy(entry.Current);
            index++;
        }

        return result;
    }

    /// <summary>Applies one compare-and-swap registration change.</summary>
    /// <param name="project">The project identifier.</param>
    /// <param name="owner">The authenticated master hash.</param>
    /// <param name="operation">Install, update, remove or rollback.</param>
    /// <param name="item">The requested registration.</param>
    /// <param name="expected">The exact current revision, or empty for installation.</param>
    /// <exception cref="ArgumentException">The input is invalid.</exception>
    /// <exception cref="InvalidOperationException">The revision or operation cannot be applied.</exception>
    /// <exception cref="IOException">The bounded state cannot be safely stored.</exception>
    internal void Apply(Guid project, string owner, string operation, SharedTool item, Guid expected)
    {
        ArgumentNullException.ThrowIfNull(item);
        ValidateName(item.Name);
        var path = PathFor(project, owner);
        lock (_gate)
        {
            var lockPath = $"{path}.lock";
            PreviewGrants.CheckFile(lockPath);
            _ = PrivateFile.TryCreate(lockPath, []);
            using var fileLock = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var state = Read(path);
            Change(state, operation, item, expected);
            ValidateState(state);
            var bytes = Encode(state);
            if (bytes.Length > MaximumBytes)
            {
                throw new IOException("Shared tool state exceeds 256 KiB.");
            }

            PreviewGrants.CheckFile(path);
            PrivateFile.Write(path, bytes);
        }
    }

    /// <summary>Rechecks live pairing and the exact current registration revision.</summary>
    /// <param name="project">The project identifier.</param>
    /// <param name="owner">The authenticated master hash.</param>
    /// <param name="name">The registration name.</param>
    /// <param name="revision">The captured registration revision.</param>
    /// <returns>Whether execution remains authorized.</returns>
    internal bool Active(Guid project, string owner, string name, Guid revision)
    {
        try
        {
            var path = PathFor(project, owner);
            return revision != Guid.Empty && PreviewGrants.IsPaired(PreviewGrants.Folder(node, nameof(node)), owner)
                && Read(path).TryGetValue(name, out var entry) && entry.Current.Revision == revision;
        }
        catch (Exception error) when (error is ArgumentException or InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Applies a change to an isolated state snapshot.</summary>
    /// <param name="state">The state.</param>
    /// <param name="operation">The operation.</param>
    /// <param name="item">The candidate.</param>
    /// <param name="expected">The required revision.</param>
    /// <exception cref="InvalidOperationException">The change conflicts or is unknown.</exception>
    private static void Change(Dictionary<string, Entry> state, string operation, SharedTool item, Guid expected)
    {
        _ = state.TryGetValue(item.Name, out var current);
        if (operation == "install")
        {
            if (expected != Guid.Empty || current is not null)
            {
                throw new InvalidOperationException("The registration already exists or has a revision precondition.");
            }

            Validate(item);
            state.Add(item.Name, new(Copy(item) with { Revision = Guid.NewGuid() }, null));
            return;
        }

        if (current is null || expected == Guid.Empty || current.Current.Revision != expected)
        {
            throw new InvalidOperationException("The registration revision changed.");
        }

        ChangeExisting(state, operation, item, current);
    }

    /// <summary>Changes an existing registration after revision validation.</summary>
    /// <param name="state">The isolated state.</param>
    /// <param name="operation">The operation.</param>
    /// <param name="item">The candidate.</param>
    /// <param name="current">The current entry.</param>
    /// <exception cref="InvalidOperationException">The operation has no valid target.</exception>
    private static void ChangeExisting(Dictionary<string, Entry> state, string operation, SharedTool item, Entry current)
    {
        switch (operation)
        {
            case "remove":
            {
                _ = state.Remove(item.Name);
                break;
            }

            case "update":
            {
                Validate(item);
                state[item.Name] = new(Copy(item) with { Revision = Guid.NewGuid() }, current.Current);
                break;
            }

            case "rollback" when current.Previous is { } previous:
            {
                state[item.Name] = new(Copy(previous) with { Revision = Guid.NewGuid() }, current.Current);
                break;
            }

            default:
            {
                throw new InvalidOperationException("The operation or rollback snapshot is unavailable.");
            }
        }
    }

    /// <summary>Copies mutable tool-name storage.</summary>
    /// <param name="item">The registration.</param>
    /// <returns>An independent registration.</returns>
    private static SharedTool Copy(SharedTool item) => item with { Tools = (string[])item.Tools.Clone() };

    /// <summary>Builds a scope path from validated identifiers.</summary>
    /// <param name="project">The project identifier.</param>
    /// <param name="owner">The master hash.</param>
    /// <returns>The private state path.</returns>
    /// <exception cref="ArgumentException">The scope is invalid.</exception>
    private string PathFor(Guid project, string owner)
    {
        if (project == Guid.Empty || owner is not { Length: HashLength } || !Hex(owner))
        {
            throw new ArgumentException("A project and authenticated master hash are required.", nameof(project));
        }

        var root = PreviewGrants.Folder(node, nameof(node));
        var directory = Path.Combine(root, "shared-tools");
        PrivateFile.CreateFolder(directory);
        _ = PreviewGrants.Folder(directory, nameof(node));
        return Path.Combine(directory, $"{project:N}-{owner}.bin");
    }

    /// <summary>Holds current and previous immutable snapshots.</summary>
    /// <param name="Current">The current registration.</param>
    /// <param name="Previous">The optional rollback registration.</param>
    private sealed record Entry(SharedTool Current, SharedTool? Previous);
}
