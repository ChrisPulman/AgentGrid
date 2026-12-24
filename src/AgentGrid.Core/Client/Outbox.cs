// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Client;

/// <summary>Keeps what the host must not miss until the host has confirmed it, and sends it again over the next connection.</summary>
/// <remarks>A command can arrive twice, so each names what it is about, and a repetition changes nothing.</remarks>
internal sealed class Outbox
{
    /// <summary>The most commands to keep for a host that is away. The oldest are given up first.</summary>
    private const int MaxWaiting = 1024;

    /// <summary>Guards everything below, and keeps the commands in order.</summary>
    private readonly Lock _gate = new();

    /// <summary>The commands that are not confirmed.</summary>
    private readonly Queue<(uint Number, byte[] Frames)> _waiting = [];

    /// <summary>The current connection.</summary>
    private FrameSender? _sender;

    /// <summary>The number of the last command.</summary>
    private uint _last;

    /// <summary>Sends a command now, or as soon as the host can be reached.</summary>
    /// <typeparam name="TState">The type of the content.</typeparam>
    /// <param name="kind">The message kind.</param>
    /// <param name="state">The content.</param>
    /// <param name="write">Writes the content.</param>
    /// <param name="canWait">Whether the command is still wanted when the host is away.</param>
    /// <returns>Whether the command is on its way or waits.</returns>
    internal bool Send<TState>(MessageKind kind, TState state, Action<FrameBuffer, TState> write, bool canWait)
    {
        lock (_gate)
        {
            if (_sender is null && !canWait)
            {
                return false;
            }

            _last++;
            var frames = Encode(kind, state, write, _last);
            _waiting.Enqueue((_last, frames));
            if (_waiting.Count > MaxWaiting)
            {
                _ = _waiting.Dequeue();
            }

            _sender?.SendEncoded(frames);
            return true;
        }
    }

    /// <summary>Uses a new connection and sends everything that is not confirmed.</summary>
    /// <param name="sender">The sender of the connection.</param>
    internal void Open(FrameSender sender)
    {
        lock (_gate)
        {
            _sender = sender;
            foreach (var (_, frames) in _waiting)
            {
                sender.SendEncoded(frames);
            }
        }
    }

    /// <summary>Stops using a connection.</summary>
    internal void Close()
    {
        lock (_gate)
        {
            _sender = null;
        }
    }

    /// <summary>Forgets the commands that the host has handled.</summary>
    /// <param name="number">The last of them.</param>
    internal void Confirm(uint number)
    {
        lock (_gate)
        {
            while (_waiting.TryPeek(out var first) && first.Number <= number)
            {
                _ = _waiting.Dequeue();
            }
        }
    }

    /// <summary>Encodes a command and the question whether it arrived.</summary>
    /// <typeparam name="TState">The type of the content.</typeparam>
    /// <param name="kind">The message kind.</param>
    /// <param name="state">The content.</param>
    /// <param name="write">Writes the content.</param>
    /// <param name="number">The number of the command.</param>
    /// <returns>Both frames.</returns>
    private static byte[] Encode<TState>(MessageKind kind, TState state, Action<FrameBuffer, TState> write, uint number)
    {
        using var buffer = new FrameBuffer();
        var start = buffer.BeginFrame(kind);
        write(buffer, state);
        buffer.EndFrame(start);
        start = buffer.BeginFrame(MessageKind.Confirm);
        buffer.WriteVarint(number);
        buffer.EndFrame(start);
        return buffer.WrittenSpan.ToArray();
    }
}
