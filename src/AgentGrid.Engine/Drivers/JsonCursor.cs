// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Finds values in a JSON line without building a document.</summary>
internal ref struct JsonCursor
{
    /// <summary>The largest text that is unescaped on the stack.</summary>
    private const int StackLimit = 512;

    /// <summary>The reader, positioned on the current value.</summary>
    private Utf8JsonReader _reader;

    /// <summary>Whether the cursor goes through the elements of an array.</summary>
    private bool _isInside;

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

    /// <summary>Gets the size of the current text or number as it is written.</summary>
    public readonly int Length => _reader.ValueSpan.Length;

    /// <summary>Finds a property of the current object.</summary>
    /// <param name="name">The property.</param>
    /// <returns>A cursor on its value, which does not exist when the property is missing.</returns>
    public readonly JsonCursor this[ReadOnlySpan<byte> name]
    {
        get
        {
            var next = this;
            next._isInside = false;
            next.Enter(name);
            return next;
        }
    }

    /// <summary>Moves to the first or next element when the cursor is on an array or one of its elements.</summary>
    /// <param name="element">A cursor on the element.</param>
    /// <returns><see langword="false"/> after the last element, and when the value is no array.</returns>
    internal bool MoveNext(out JsonCursor element)
    {
        element = default;
        if (!Exists || !(_isInside || _reader.TokenType == JsonTokenType.StartArray) || !_reader.Read() || _reader.TokenType == JsonTokenType.EndArray)
        {
            Exists = false;
            return false;
        }

        element = this;
        _isInside = true;
        element._isInside = false;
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
    internal readonly string GetString()
    {
        if (!Exists || _reader.TokenType != JsonTokenType.String)
        {
            return string.Empty;
        }

        try
        {
            return _reader.GetString()!;
        }
        catch (InvalidOperationException)
        {
            return Encoding.UTF8.GetString(Repair());
        }
    }

    /// <summary>Reads the current number.</summary>
    /// <returns>The number, or zero when there is none.</returns>
    internal readonly long GetInt64() =>
        Exists && _reader.TokenType == JsonTokenType.Number && _reader.TryGetInt64(out var value) ? value : 0;

    /// <summary>Reads the current number, which can have decimals.</summary>
    /// <returns>The number, or zero when there is none.</returns>
    internal readonly double GetDouble() =>
        Exists && _reader.TokenType == JsonTokenType.Number && _reader.TryGetDouble(out var value) ? value : 0;

    /// <summary>Checks how the current text begins.</summary>
    /// <param name="text">The beginning, without a character that JSON escapes.</param>
    /// <returns>Whether it begins so.</returns>
    internal readonly bool StartsWith(ReadOnlySpan<byte> text) =>
        Exists && _reader.TokenType == JsonTokenType.String && _reader.ValueSpan.StartsWith(text);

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
        sink.Text(channel, TryCopy(buffer, out var length) ? buffer[..length] : Repair());
        if (rented is not null)
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>Copies the current text.</summary>
    /// <param name="buffer">Receives the text.</param>
    /// <param name="length">The length of the text.</param>
    /// <returns><see langword="false"/> when the text has half a character.</returns>
    private readonly bool TryCopy(Span<byte> buffer, out int length)
    {
        try
        {
            length = _reader.CopyString(buffer);
            return true;
        }
        catch (InvalidOperationException)
        {
            length = 0;
            return false;
        }
    }

    /// <summary>Reads a text with half a character. An agent writes one when it shortens a text in the middle of an emoji.</summary>
    /// <returns>The text with a sign in the place of that character.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private readonly byte[] Repair() => Encoding.UTF8.GetBytes(Regex.Unescape(Encoding.UTF8.GetString(_reader.ValueSpan)));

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
