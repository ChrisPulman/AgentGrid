// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.Core.Contracts;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.App.Services;

/// <summary>Collects the events of all hosts and hands them to the user interface at most once per frame.</summary>
/// <param name="sequencer">Runs work on the user interface's thread.</param>
/// <param name="handle">Handles one event.</param>
/// <param name="drained">Flushes durable state after the complete frame is applied.</param>
internal sealed class Inbox(ISequencer sequencer, Action<FeedEvent> handle, Action? drained = null) : IWorkItem
{
    /// <summary>The characters that are converted without a rented buffer.</summary>
    private const int StackSize = 512;

    /// <summary>The time between two updates. Text that arrives in between is shown together.</summary>
    private static readonly long _frame = System.Diagnostics.Stopwatch.Frequency / 30;

    /// <summary>Guards the events.</summary>
    private readonly Lock _gate = new();

    /// <summary>The events that wait.</summary>
    private List<FeedEvent> _waiting = [];

    /// <summary>The events that are being handled.</summary>
    private List<FeedEvent> _handling = [];

    /// <summary>Whether shutdown has taken ownership of the final frame.</summary>
    private bool _closed;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Execute() => Drain(close: false);

    /// <summary>Flushes the last frame on the UI thread before the profile is closed.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Close() => Drain(close: true);

    /// <summary>Adds an event.</summary>
    /// <param name="item">The event.</param>
    internal void Add(in FeedEvent item)
    {
        bool isFirst;
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            isFirst = _waiting.Count == 0;
            _waiting.Add(item);
        }

        if (!isFirst)
        {
            return;
        }

        sequencer.Schedule(this, sequencer.Timestamp + _frame);
    }

    /// <summary>Adds text. It joins the text that waits when nothing else happened in between.</summary>
    /// <param name="hostId">The host.</param>
    /// <param name="kind">The kind of text.</param>
    /// <param name="lane">The part of the task.</param>
    /// <param name="utf8">The text.</param>
    /// <param name="sequence">The last host event represented by the text.</param>
    internal void AddText(Guid hostId, FeedKind kind, LaneKey lane, ReadOnlySpan<byte> utf8, uint sequence = 0)
    {
        char[]? rented = null;
        var length = Encoding.UTF8.GetMaxCharCount(utf8.Length);
        var characters = length <= StackSize ? stackalloc char[StackSize] : rented = ArrayPool<char>.Shared.Rent(length);
        var text = characters[..Encoding.UTF8.GetChars(utf8, characters)];
        if (!TryJoin(hostId, kind, lane, text, sequence))
        {
            Add(new(hostId, kind, lane, 0, new StringBuilder().Append(text), null) { Sequence = sequence });
        }

        if (rented is not null)
        {
            ArrayPool<char>.Shared.Return(rented);
        }
    }

    /// <summary>Applies queued events at most once, including when a frame was already scheduled at shutdown.</summary>
    /// <param name="close">Whether future events should be left for the next connection.</param>
    private void Drain(bool close)
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _closed = close;
            (_waiting, _handling) = (_handling, _waiting);
        }

        foreach (var item in _handling)
        {
            handle(item);
        }

        _handling.Clear();
        drained?.Invoke();
    }

    /// <summary>Appends text to the last event that waits.</summary>
    /// <param name="hostId">The host.</param>
    /// <param name="kind">The kind of text.</param>
    /// <param name="lane">The part of the task.</param>
    /// <param name="text">The text.</param>
    /// <param name="sequence">The last host event represented by the text.</param>
    /// <returns>Whether the last event is text of the same kind and place.</returns>
    private bool TryJoin(Guid hostId, FeedKind kind, LaneKey lane, ReadOnlySpan<char> text, uint sequence)
    {
        lock (_gate)
        {
            if (_waiting.Count == 0 || _waiting[^1] is not { Text: { } builder } last || last.HostId != hostId || last.Kind != kind || last.Lane != lane)
            {
                return false;
            }

            _ = builder.Append(text);
            _waiting[^1] = last with { Sequence = sequence };
            return true;
        }
    }
}
