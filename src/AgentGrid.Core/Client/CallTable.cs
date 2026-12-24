// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Client;

/// <summary>Matches replies with the calls that wait for them. A call that lost its connection is asked again over the next one, and the host does the work once.</summary>
internal sealed class CallTable
{
    /// <summary>Guards everything below.</summary>
    private readonly Lock _gate = new();

    /// <summary>The calls without a reply.</summary>
    private readonly Dictionary<uint, (FrameBuffer Question, TaskCompletionSource<byte[]> Reply)> _open = [];

    /// <summary>The current connection.</summary>
    private FrameSender? _sender;

    /// <summary>Whether the host was there a moment ago, so that a call can wait for the next connection.</summary>
    private bool _isExpected;

    /// <summary>The number of the last call.</summary>
    private uint _last;

    /// <summary>Sends a call.</summary>
    /// <typeparam name="TState">The type of the content.</typeparam>
    /// <param name="call">What to ask for.</param>
    /// <param name="state">The content.</param>
    /// <param name="write">Writes the content.</param>
    /// <param name="id">The number of the call.</param>
    /// <returns>What the reply completes.</returns>
    /// <exception cref="IOException">The host is not connected.</exception>
    internal TaskCompletionSource<byte[]> Send<TState>(HostCall call, TState state, Action<FrameBuffer, TState> write, out uint id)
    {
        lock (_gate)
        {
            if (_sender is null && !_isExpected)
            {
                throw new IOException("The host is not connected.");
            }

            id = ++_last;
            var question = new FrameBuffer();
            var start = question.BeginFrame(MessageKind.Call);
            question.WriteVarint(id);
            question.WriteCount((int)call);
            write(question, state);
            question.EndFrame(start);
            var reply = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            _open.Add(id, (question, reply));
            _sender?.SendEncoded(question.WrittenSpan);
            return reply;
        }
    }

    /// <summary>Uses a new connection and asks everything again that has no reply.</summary>
    /// <param name="sender">The sender of the connection.</param>
    internal void Open(FrameSender sender)
    {
        lock (_gate)
        {
            _sender = sender;
            foreach (var (question, _) in _open.Values)
            {
                sender.SendEncoded(question.WrittenSpan);
            }
        }
    }

    /// <summary>Stops using a connection.</summary>
    internal void Close()
    {
        lock (_gate)
        {
            _sender = null;
            _isExpected = true;
        }
    }

    /// <summary>Forgets a call.</summary>
    /// <param name="id">The number of the call.</param>
    internal void Remove(uint id) => _ = Take(id);

    /// <summary>Completes a call.</summary>
    /// <param name="payload">The reply.</param>
    internal void Complete(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload);
        if (Take(reader.ReadVarint()) is not { } reply)
        {
            return;
        }

        var problem = reader.ReadString();
        _ = problem.Length == 0
            ? reply.TrySetResult(reader.ReadRest().ToArray())
            : reply.TrySetException(new InvalidOperationException(problem));
    }

    /// <summary>Gives up all calls, because the host stays away.</summary>
    internal void Abandon()
    {
        lock (_gate)
        {
            foreach (var (question, reply) in _open.Values)
            {
                question.Dispose();
                _ = reply.TrySetException(new IOException("The connection to the host was lost. The host may have done it all the same."));
            }

            _open.Clear();
            _isExpected = false;
        }
    }

    /// <summary>Takes a call out of the table.</summary>
    /// <param name="id">The number of the call.</param>
    /// <returns>Its reply, or <see langword="null"/> when nobody waits for it.</returns>
    private TaskCompletionSource<byte[]>? Take(uint id)
    {
        lock (_gate)
        {
            if (!_open.Remove(id, out var call))
            {
                return null;
            }

            call.Question.Dispose();
            return call.Reply;
        }
    }
}
