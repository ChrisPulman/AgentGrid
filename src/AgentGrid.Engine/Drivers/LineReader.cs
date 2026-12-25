// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;

namespace AgentGrid.Engine.Drivers;

/// <summary>Splits a stream into lines inside one pooled buffer.</summary>
/// <param name="stream">The stream.</param>
internal sealed class LineReader(Stream stream) : IDisposable
{
    /// <summary>The capacity the buffer starts with.</summary>
    private const int InitialCapacity = 32 * 1024;

    /// <summary>The longest line to accept. Tool results can be large.</summary>
    private const int MaxLine = 64 * 1024 * 1024;

    /// <summary>How much larger each new buffer is.</summary>
    private const int Growth = 2;

    /// <summary>The pooled storage.</summary>
    private byte[] _bytes = ArrayPool<byte>.Shared.Rent(InitialCapacity);

    /// <summary>The start of the unread bytes.</summary>
    private int _start;

    /// <summary>The end of the unread bytes.</summary>
    private int _end;

    /// <summary>Gets the current line without its ending, which is valid until the next read.</summary>
    public ReadOnlyMemory<byte> Line { get; private set; }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_bytes.Length == 0)
        {
            return;
        }

        ArrayPool<byte>.Shared.Return(_bytes);
        _bytes = [];
        Line = default;
    }

    /// <summary>Reads the next line.</summary>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns><see langword="false"/> at the end of the stream.</returns>
    internal async ValueTask<bool> ReadAsync(CancellationToken cancellationToken)
    {
        var searched = 0;
        while (true)
        {
            var length = _bytes.AsSpan(_start + searched, _end - _start - searched).IndexOf((byte)'\n');
            if (length >= 0)
            {
                Line = _bytes.AsMemory(_start, searched + length);
                _start += searched + length + 1;
                return true;
            }

            searched = _end - _start;
            MakeRoom();
            var read = await stream.ReadAsync(_bytes.AsMemory(_end), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                Line = _bytes.AsMemory(_start, searched);
                _start = _end;
                return searched > 0;
            }

            _end += read;
        }
    }

    /// <summary>Reads a text whose length was announced.</summary>
    /// <param name="length">The number of bytes.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns><see langword="false"/> when the stream ends before.</returns>
    /// <exception cref="InvalidDataException">The text is too long.</exception>
    internal async ValueTask<bool> ReadAsync(int length, CancellationToken cancellationToken)
    {
        if (length is < 0 or > MaxLine)
        {
            throw new InvalidDataException("The agent announced a text that is too long.");
        }

        while (_end - _start < length)
        {
            MakeRoom();
            var read = await stream.ReadAsync(_bytes.AsMemory(_end), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            _end += read;
        }

        Line = _bytes.AsMemory(_start, length);
        _start += length;
        return true;
    }

    /// <summary>Makes sure that at least one byte can be read.</summary>
    /// <exception cref="InvalidDataException">The line is too long.</exception>
    private void MakeRoom()
    {
        if (_end < _bytes.Length)
        {
            return;
        }

        var unread = _bytes.AsSpan(_start, _end - _start);
        if (_start > 0)
        {
            unread.CopyTo(_bytes);
        }
        else
        {
            if (_bytes.Length >= MaxLine)
            {
                throw new InvalidDataException("The agent wrote a line that is too long.");
            }

            var larger = ArrayPool<byte>.Shared.Rent(_bytes.Length * Growth);
            unread.CopyTo(larger);
            ArrayPool<byte>.Shared.Return(_bytes);
            _bytes = larger;
        }

        _end -= _start;
        _start = 0;
    }
}
