// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Projects;

/// <summary>Retains bounded attribution evidence in private local storage for one checkout.</summary>
internal static partial class OriginStore
{
    /// <summary>The maximum number of observations retained.</summary>
    internal const int MaximumEvents = 2000;

    /// <summary>The largest serialized attribution ledger.</summary>
    private const int MaximumBytes = 2 * 1024 * 1024;

    /// <summary>The fraction of retained evidence removed when encoding exceeds the byte budget.</summary>
    private const int TrimDivisor = 2;

    /// <summary>Gets whether this checkout has opted in to evidence collection.</summary>
    /// <param name="root">The existing checkout.</param>
    /// <param name="token">Stops storage access.</param>
    /// <returns>Whether collection is enabled.</returns>
    internal static async Task<bool> EnabledAsync(string root, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var file = Location(root);
        NoLink(file);
        if (!File.Exists(file))
        {
            return false;
        }

        await using var lease = await AcquireAsync(file, token).ConfigureAwait(false);
        return Read(file).Enabled;
    }

    /// <summary>Changes collection and discards all observations when disabled.</summary>
    /// <param name="root">The existing checkout.</param>
    /// <param name="enabled">Whether evidence may be collected.</param>
    /// <param name="token">Stops storage access.</param>
    /// <returns>The durable preference update.</returns>
    internal static async Task SetEnabledAsync(string root, bool enabled, CancellationToken token)
    {
        var file = Location(root);
        await using var lease = await AcquireAsync(file, token).ConfigureAwait(false);
        var state = enabled ? Read(file) with { Enabled = true } : new OriginStoreState(false, []);
        Write(file, state);
    }

    /// <summary>Reads retained observations in capture order.</summary>
    /// <param name="root">The existing checkout.</param>
    /// <param name="token">Stops storage access.</param>
    /// <returns>A detached copy of the retained evidence.</returns>
    internal static async Task<OriginEvent[]> ReadAsync(string root, CancellationToken token)
    {
        var file = Location(root);
        await using var lease = await AcquireAsync(file, token).ConfigureAwait(false);
        var state = Read(file);
        return state.Enabled ? state.Events : [];
    }

    /// <summary>Appends an atomic batch while retaining the most recent bounded observations.</summary>
    /// <param name="root">The existing checkout.</param>
    /// <param name="events">The observed transitions.</param>
    /// <param name="token">Stops storage access.</param>
    /// <returns>The durable update, or no change while collection is disabled.</returns>
    /// <exception cref="ArgumentNullException">The batch is missing.</exception>
    internal static async Task AppendAsync(string root, OriginEvent[] events, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(events);
        var file = Location(root);
        await using var lease = await AcquireAsync(file, token).ConfigureAwait(false);
        var state = Read(file);
        if (!state.Enabled || events.Length == 0)
        {
            return;
        }

        foreach (var entry in events)
        {
            Validate(entry);
        }

        var freshCount = Math.Min(events.Length, MaximumEvents);
        var retainedCount = Math.Min(state.Events.Length, MaximumEvents - freshCount);
        var combined = new OriginEvent[retainedCount + freshCount];
        state.Events.AsSpan(state.Events.Length - retainedCount).CopyTo(combined);
        events.AsSpan(events.Length - freshCount).CopyTo(combined.AsSpan(retainedCount));
        Write(file, new(true, combined));
    }

    /// <summary>Reads only a complete bounded ledger.</summary>
    /// <param name="file">The private ledger path.</param>
    /// <returns>The retained state or the default disabled preference.</returns>
    /// <exception cref="InvalidDataException">The ledger cannot be interpreted safely.</exception>
    private static OriginStoreState Read(string file)
    {
        NoLink(file);
        if (!File.Exists(file))
        {
            return new(false, []);
        }

        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length > MaximumBytes)
        {
            throw new InvalidDataException("The attribution ledger exceeds its storage limit.");
        }

        try
        {
            var content = new byte[stream.Length];
            stream.ReadExactly(content);
            var state = JsonSerializer.Deserialize(content, OriginStoreJsonContext.Default.OriginStoreState);
            if (state?.Events is null || state.Events.Length > MaximumEvents)
            {
                throw new InvalidDataException("The attribution ledger is invalid.");
            }

            foreach (var entry in state.Events)
            {
                Validate(entry);
            }

            return state;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The attribution ledger is invalid. Disable collection to clear it.", exception);
        }
    }

    /// <summary>Atomically replaces a private ledger, dropping oldest evidence to fit.</summary>
    /// <param name="file">The ledger path.</param>
    /// <param name="state">The new state.</param>
    private static void Write(string file, OriginStoreState state)
    {
        NoLink(file);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(state, OriginStoreJsonContext.Default.OriginStoreState);
        while (bytes.Length > MaximumBytes)
        {
            state = state with { Events = state.Events[(state.Events.Length / TrimDivisor)..] };
            bytes = JsonSerializer.SerializeToUtf8Bytes(state, OriginStoreJsonContext.Default.OriginStoreState);
        }

        PrivateFile.Write(file, bytes);
    }
}
