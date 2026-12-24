// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Finds values in a JSON line without building a document.</summary>
internal ref struct JsonCursor
{
    /// <summary>The largest text that is unescaped on the stack.</summary>
    private const int StackLimit = 512;

    /// <summary>The reader, positioned on the current value.</summary>
    private Utf8JsonReader _reader;

    /// <summary>Initializes a new instance of the <see cref="JsonCursor"/> struct on the root value.</summary>
    /// <param name="line">The JSON text.</param>
    public JsonCursor(ReadOnlySpan<byte> line)
    {
        _reader = new(line);
        Exists = _reader.Read();
    }

    /// <summary>Gets a value indicating whether the cursor is on a value other than null.</summary>
    public bool Exists { get; private set; }

    /// <summary>Gets the token under the cursor.</summary>
    public readonly JsonTokenType Token => _reader.TokenType;

    /// <summary>Finds a property of the current object.</summary>
    /// <param name="name">The property.</param>
    /// <returns>A cursor on its value, which does not exist when the property is missing.</returns>
    public readonly JsonCursor this[ReadOnlySpan<byte> name]
    {
        get
        {
            var next = this;
            next.Enter(name);
            return next;
        }
    }

    /// <summary>Moves to the first or next element when the cursor is on an array or one of its elements.</summary>
    /// <param name="element">A cursor on the element.</param>
    /// <returns><see langword="false"/> after the last element.</returns>
    internal bool MoveNext(out JsonCursor element)
    {
        element = default;
        if (!Exists)
        {
            return false;
        }

        _ = _reader.Read();
        if (_reader.TokenType == JsonTokenType.EndArray)
        {
            Exists = false;
            return false;
        }

        element = this;
        _reader.Skip();
        return true;
    }

    /// <summary>Moves to the first or next property when the cursor is on an object or one of its properties.</summary>
    /// <param name="name">The name of the property.</param>
    /// <param name="value">A cursor on its value.</param>
    /// <returns><see langword="false"/> after the last property.</returns>
    internal bool MoveNext(out string name, out JsonCursor value)
    {
        name = string.Empty;
        value = default;
        if (!Exists || !_reader.Read() || _reader.TokenType != JsonTokenType.PropertyName)
        {
            Exists = false;
            return false;
        }

        name = _reader.GetString()!;
        _ = _reader.Read();
        value = this;
        _reader.Skip();
        return true;
    }

    /// <summary>Compares the current text.</summary>
    /// <param name="text">The text to compare with.</param>
    /// <returns>Whether they are equal.</returns>
    internal readonly bool Is(ReadOnlySpan<byte> text) =>
        Exists && _reader.TokenType == JsonTokenType.String && _reader.ValueTextEquals(text);

    /// <summary>Reads the current text.</summary>
    /// <returns>The text, or an empty string when there is none.</returns>
    internal readonly string GetString() =>
        Exists && _reader.TokenType == JsonTokenType.String ? _reader.GetString()! : string.Empty;

    /// <summary>Reads the current number.</summary>
    /// <returns>The number, or zero when there is none.</returns>
    internal readonly long GetInt64() =>
        Exists && _reader.TokenType == JsonTokenType.Number && _reader.TryGetInt64(out var value) ? value : 0;

    /// <summary>Copies the raw JSON of the current value.</summary>
    /// <param name="line">The text the cursor was created on.</param>
    /// <returns>The JSON.</returns>
    internal readonly byte[] CopyRaw(ReadOnlySpan<byte> line)
    {
        var end = _reader;
        end.Skip();
        return line[(int)_reader.TokenStartIndex..(int)end.BytesConsumed].ToArray();
    }

    /// <summary>Hands the current text to a sink without creating a string.</summary>
    /// <param name="sink">The sink.</param>
    /// <param name="channel">The kind of text.</param>
    internal readonly void Stream(IRunSink sink, OutputChannel channel)
    {
        if (!Exists || _reader.TokenType != JsonTokenType.String)
        {
            return;
        }

        if (!_reader.ValueIsEscaped)
        {
            sink.Text(channel, _reader.ValueSpan);
            return;
        }

        var size = _reader.ValueSpan.Length;
        byte[]? rented = null;
        var buffer = size <= StackLimit ? stackalloc byte[StackLimit] : rented = ArrayPool<byte>.Shared.Rent(size);
        sink.Text(channel, buffer[.._reader.CopyString(buffer)]);
        if (rented is not null)
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>Moves to the value of a property.</summary>
    /// <param name="name">The property.</param>
    private void Enter(ReadOnlySpan<byte> name)
    {
        if (!Exists || _reader.TokenType != JsonTokenType.StartObject)
        {
            Exists = false;
            return;
        }

        while (_reader.Read() && _reader.TokenType == JsonTokenType.PropertyName)
        {
            var found = _reader.ValueTextEquals(name);
            _ = _reader.Read();
            if (found)
            {
                Exists = _reader.TokenType != JsonTokenType.Null;
                return;
            }

            _reader.Skip();
        }

        Exists = false;
    }
}
