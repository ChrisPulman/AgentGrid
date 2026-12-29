// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.TestDevices;

/// <summary>Holds connection-owned device capabilities only in memory.</summary>
internal static class TaskDeviceRelay
{
    /// <summary>The explicit child environment variable.</summary>
    internal const string Variable = "AGENTGRID_TEST_DEVICE";

    /// <summary>Live grants indexed by their authenticated scope.</summary>
    private static readonly ConcurrentDictionary<Key, Entry> _entries = new();

    /// <summary>Registers an authenticated connection until it closes.</summary>
    /// <param name="node">Node profile.</param>
    /// <param name="owner">Authenticated owner hash.</param>
    /// <param name="task">Captured task.</param>
    /// <param name="device">Exact selected device.</param>
    /// <param name="credential">Private capability.</param>
    /// <param name="token">Connection lifetime.</param>
    /// <returns>Registration lifetime.</returns>
    internal static IDisposable Register(string node, string owner, Guid task, TaskDevice device, string credential, CancellationToken token)
    {
        var key = new Key(node, owner, task, device.HostId, device.TargetId);
        const int minutes = 10;
        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        lifetime.CancelAfter(TimeSpan.FromMinutes(minutes));
        var entry = new Entry(credential, lifetime.Token);
        _entries[key] = entry;
        return new Registration(key, entry, lifetime);
    }

    /// <summary>Resolves only a live task, owner, profile, host and target match at provider launch.</summary>
    /// <param name="request">Provider turn.</param>
    /// <param name="host">Executing host.</param>
    /// <param name="cloud">Whether hosted remotely.</param>
    /// <param name="node">Node profile.</param>
    /// <param name="owner">Authenticated submitting identity.</param>
    /// <returns>Explicit private child environment.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static IReadOnlyDictionary<string, string> Environment(RunRequest request, Guid host, bool cloud, string node, string? owner) =>
        Environment(request, host, cloud, node, owner, () => owner is not null && DeviceGrants.Allows(node, owner));

    /// <summary>Resolves a capability against current host-owner consent.</summary>
    /// <param name="request">Provider turn.</param>
    /// <param name="host">Executing host.</param>
    /// <param name="cloud">Whether hosted remotely.</param>
    /// <param name="node">Node profile.</param>
    /// <param name="owner">Authenticated submitting identity.</param>
    /// <param name="allows">Current consent check.</param>
    /// <returns>Explicit private child environment.</returns>
    internal static IReadOnlyDictionary<string, string> Environment(RunRequest request, Guid host, bool cloud, string node, string? owner, Func<bool> allows)
    {
        if (owner is null || !Eligible(request, host, cloud) || !allows())
        {
            return System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty;
        }

        Entry? match = null;
        foreach (var pair in _entries)
        {
            if (!Matches(pair.Key, request, host, node, owner) || pair.Value.Token.IsCancellationRequested)
            {
                continue;
            }

            if (match is not null)
            {
                return System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty;
            }

            match = pair.Value;
        }

        return match is null ? System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty : new Dictionary<string, string> { [Variable] = match.Credential };
    }

    /// <summary>Checks the execution boundary before looking up any credentials.</summary>
    /// <param name="request">Provider turn.</param>
    /// <param name="host">Executing host.</param>
    /// <param name="cloud">Whether cloud hosted.</param>
    /// <returns>Whether local lookup is permitted.</returns>
    private static bool Eligible(RunRequest request, Guid host, bool cloud) =>
        !cloud && request.TaskId != Guid.Empty && host != Guid.Empty && (request.Device is null || request.Device.HostId == host);

    /// <summary>Matches authenticated scope and an optional explicit task selection.</summary>
    /// <param name="key">Registration identity.</param>
    /// <param name="request">Provider turn.</param>
    /// <param name="host">Executing host.</param>
    /// <param name="node">Node profile.</param>
    /// <param name="owner">Authenticated submitting identity.</param>
    /// <returns>Whether the registered scope matches.</returns>
    private static bool Matches(Key key, RunRequest request, Guid host, string node, string owner) =>
        key.Node == node && key.Owner == owner && key.Task == request.TaskId && key.Host == host
        && (request.Device is null || (request.Device.TargetId == "auto" ? TaskDevice.IsVirtual(key.Target) : key.Target == request.Device.TargetId));

    /// <summary>Removes only the registration owned by this connection.</summary>
    /// <param name="key">Scope identity.</param>
    /// <param name="entry">Owned generation.</param>
    /// <param name="lifetime">Owned expiration timer.</param>
    private sealed class Registration(Key key, Entry entry, CancellationTokenSource lifetime) : IDisposable
    {
        /// <inheritdoc/>
        public void Dispose()
        {
            _ = ((ICollection<KeyValuePair<Key, Entry>>)_entries).Remove(new(key, entry));
            lifetime.Dispose();
        }
    }

    /// <summary>The task and authenticated host scope of a grant.</summary>
    /// <param name="Node">Node profile.</param>
    /// <param name="Owner">Authenticated identity.</param>
    /// <param name="Task">Task identity.</param>
    /// <param name="Host">Executing host.</param>
    /// <param name="Target">Selected target.</param>
    private sealed record Key(string Node, string Owner, Guid Task, Guid Host, string Target);

    /// <summary>A capability bounded by connection lifetime and time.</summary>
    /// <param name="Credential">Private capability.</param>
    /// <param name="Token">Connection lifetime.</param>
    private sealed record Entry(string Credential, CancellationToken Token);
}
