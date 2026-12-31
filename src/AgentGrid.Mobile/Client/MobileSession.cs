// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Mobile;

namespace AgentGrid.Mobile.Client;

/// <summary>Coordinates pairing, encrypted cache, and durable FIFO follow-ups.</summary>
internal sealed partial class MobileSession : IDisposable
{
    /// <summary>Serializes asynchronous network operations.</summary>
    private readonly SemaphoreSlim _operations = new(1, 1);

    /// <summary>Protects snapshots and the pairing generation.</summary>
    private readonly object _sync = new();

    /// <summary>The encrypted private store.</summary>
    private readonly MobileStore _store;

    /// <summary>The pairing transport.</summary>
    private readonly Func<string, string, CancellationToken, Task<MobileEndpoint>> _pair;

    /// <summary>The authenticated transport.</summary>
    private readonly Func<MobileEndpoint, MobileRequest, CancellationToken, Task<MobileReply>> _send;

    /// <summary>The current durable state.</summary>
    private MobileState _state;

    /// <summary>Invalidates completions after forgetting or replacing a pair.</summary>
    private long _generation;

    /// <summary>Whether sensitive resources have been released.</summary>
    private bool _disposed;

    /// <summary>Initializes a new instance of the <see cref="MobileSession"/> class.</summary>
    /// <param name="folder">Application-private storage.</param>
    /// <param name="key">Platform-secured 256-bit key.</param>
    internal MobileSession(string folder, byte[] key)
        : this(folder, key, MobileTransport.PairAsync, MobileTransport.SendAsync)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="MobileSession"/> class with a transport.</summary>
    /// <param name="folder">Application-private storage.</param>
    /// <param name="key">Platform-secured key.</param>
    /// <param name="pair">Pair transport.</param>
    /// <param name="send">Request transport.</param>
    internal MobileSession(
        string folder,
        byte[] key,
        Func<string, string, CancellationToken, Task<MobileEndpoint>> pair,
        Func<MobileEndpoint, MobileRequest, CancellationToken, Task<MobileReply>> send)
    {
        _store = new(folder, key);
        _state = _store.Load();
        _pair = pair;
        _send = send;
    }

    /// <summary>Gets all paired Masters, with the selected Master first.</summary>
    internal MobileEndpoint[] Masters
    {
        get
        {
            lock (_sync)
            {
                return _state.Endpoint is { } endpoint
                    ? [endpoint, .. Array.ConvertAll(_state.OtherMasters, static state => state.Endpoint!)]
                    : [];
            }
        }
    }

    /// <summary>Gets whether this device is paired.</summary>
    internal bool Paired => _state.Endpoint is not null;

    /// <summary>Gets the paired device identifier.</summary>
    internal string DeviceId => _state.Endpoint?.DeviceId ?? string.Empty;

    /// <summary>Gets the number of durable pending follow-ups.</summary>
    internal int Pending => _state.Outbox.Length;

    /// <summary>Gets the cached tasks.</summary>
    internal MobileTask[] Tasks => _state.Tasks;

    /// <summary>Gets the last cached task detail.</summary>
    internal MobileDetail? Detail => _state.Detail;

    /// <summary>Gets the permissions received for the selected pairing.</summary>
    internal MobileGrants? Grants => _state.Grants;

    /// <summary>Gets whether the most recent request reached the paired host.</summary>
    internal bool Online { get; private set; }

    /// <summary>Gets an actionable connection or queue status.</summary>
    internal string Status { get; private set; } = "Connect to refresh cached tasks.";

    /// <summary>Releases encryption material and invalidates in-flight responses.</summary>
    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _generation++;
            _state = new();
            _store.Dispose();
            _operations.Dispose();
        }
    }

    /// <summary>Selects a saved Master and its isolated private snapshot.</summary>
    /// <param name="device">The registered endpoint device identifier.</param>
    /// <exception cref="ArgumentException">The Master is unknown.</exception>
    internal void SelectMaster(string device)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_state.Endpoint?.DeviceId == device)
            {
                return;
            }

            var selected = Array.Find(_state.OtherMasters, state => state.Endpoint?.DeviceId == device)
                ?? throw new ArgumentException("The Master is not paired.", nameof(device));
            Commit(selected with { OtherMasters = [.. Array.FindAll(_state.OtherMasters, state => state.Endpoint?.DeviceId != device), _state with { OtherMasters = [] }] });
            _generation++;
            Online = false;
            Status = "Master selected. Refresh to connect.";
        }
    }

    /// <summary>Deletes credentials, cached data, and pending follow-ups.</summary>
    internal void Forget()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _generation++;
            RemoveActive();
            Online = false;
            Status = Paired ? "Previous Master forgotten. Refresh to connect." : "Device forgotten. Pair again to connect.";
        }
    }

    /// <summary>Discards all unsent follow-ups, including refused entries.</summary>
    internal void DiscardPending()
    {
        lock (_sync)
        {
            Commit(_state with { Outbox = [] });
            Status = "Pending follow-ups discarded.";
        }
    }

    /// <summary>Removes the active pairing while preserving every other Master.</summary>
    private void RemoveActive()
    {
        if (_state.OtherMasters.Length == 0)
        {
            _store.Clear();
            _state = new();
            return;
        }

        Commit(_state.OtherMasters[0] with { OtherMasters = _state.OtherMasters[1..] });
    }

    /// <summary>Commits state before exposing it.</summary>
    /// <param name="state">The next snapshot.</param>
    /// <exception cref="InvalidOperationException">The encrypted state could not be saved.</exception>
    private void Commit(MobileState state)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        try
        {
            _store.Save(state);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Cannot save changes on this device. Check available storage and try again.", error);
        }

        _state = state;
    }

    /// <summary>Rejects an obsolete response.</summary>
    /// <param name="generation">The operation generation.</param>
    /// <exception cref="OperationCanceledException">The device pairing changed.</exception>
    private void Check(long generation)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (generation != _generation)
        {
            throw new OperationCanceledException("Pairing changed during the request.");
        }
    }
}
