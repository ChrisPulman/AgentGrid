// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Drivers;
using BenchmarkDotNet.Attributes;

namespace AgentGrid.Benchmarks;

/// <summary>Measures what happens to each piece of text an agent streams, which is the busiest path.</summary>
[MemoryDiagnoser]
[DebuggerDisplay("{_counter.Bytes} bytes")]
public class TextBenchmarks
{
    /// <summary>The run.</summary>
    private static readonly Guid _run = new("4b7c5a2e-93d1-4c55-9f0e-6f3a5e7d1c20");

    /// <summary>The encoded text. It lives as long as the process.</summary>
    private static readonly FrameBuffer _frame = new();

    /// <summary>Counts the text.</summary>
    private readonly TextCounter _counter = new();

    /// <summary>The payload of the encoded text.</summary>
    private byte[] _payload = [];

    /// <summary>Gets the line an agent writes.</summary>
    private static ReadOnlySpan<byte> Line => """
        {"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"The build passes on all three systems.\n"}},"session_id":"5b1a","uuid":"2f9c"}
        """u8;

    /// <summary>Gets the text in the line.</summary>
    private static ReadOnlySpan<byte> Text => "The build passes on all three systems.\n"u8;

    /// <summary>Prepares the payload.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var header = EncodeText() - Encode(static (_, _) => { });
        _ = EncodeText();
        _payload = _frame.WrittenSpan[^header..].ToArray();
    }

    /// <summary>Finds the text in the line of an agent.</summary>
    /// <returns>The bytes so far.</returns>
    [Benchmark]
    public long ReadAgentLine()
    {
        var root = new JsonCursor(Line);
        root["event"u8]["delta"u8]["text"u8].Stream(_counter, OutputChannel.Answer);
        return _counter.Bytes;
    }

    /// <summary>Encodes the text for the connection.</summary>
    /// <returns>The size of the frame.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int EncodeText() => Encode(static (frame, run) =>
    {
        frame.WriteGuid(run);
        frame.WriteVarint(1);
        frame.WriteCount(0);
        frame.WriteCount((int)OutputChannel.Answer);
        frame.WriteUtf8(Text);
    });

    /// <summary>Decodes the text on the other side.</summary>
    /// <returns>The bytes so far.</returns>
    [Benchmark]
    public long DecodeText()
    {
        RunEventReader.Dispatch(MessageKind.RunText, _payload, _counter);
        return _counter.Bytes;
    }

    /// <summary>Encodes one frame.</summary>
    /// <param name="write">Writes the payload.</param>
    /// <returns>The size of the frame.</returns>
    private static int Encode(Action<FrameBuffer, Guid> write)
    {
        _frame.Clear();
        var start = _frame.BeginFrame(MessageKind.RunText);
        write(_frame, _run);
        _frame.EndFrame(start);
        return _frame.Length;
    }
}
