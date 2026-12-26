// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;

namespace AgentGrid.App.Services;

/// <summary>Creates the sound of a notification: two soft tones, one after the other.</summary>
internal static class Chime
{
    /// <summary>The bytes before the sound in a WAV file.</summary>
    internal const int HeaderSize = 44;

    /// <summary>The samples in a second.</summary>
    private const int Rate = 22_050;

    /// <summary>The samples of one tone.</summary>
    private const int ToneLength = Rate / 4;

    /// <summary>The bytes of one sample.</summary>
    private const int SampleSize = sizeof(short);

    /// <summary>The loudest a sample gets, which leaves room below the limit.</summary>
    private const double Loudest = short.MaxValue * 0.8;

    /// <summary>How fast a tone fades.</summary>
    private const double Fading = 5;

    /// <summary>The part of a tone in which it gets louder, so that it does not click.</summary>
    private const double Rise = 0.02;

    /// <summary>The bytes of the format block.</summary>
    private const int FormatSize = 16;

    /// <summary>The bytes that the size at the start does not count.</summary>
    private const int Before = 8;

    /// <summary>The mark of a file with blocks.</summary>
    private const int Riff = 0x4646_4952;

    /// <summary>The mark of a sound.</summary>
    private const int Wave = 0x4556_4157;

    /// <summary>The mark of the format block.</summary>
    private const int Format = 0x2074_6D66;

    /// <summary>The mark of the block with the samples.</summary>
    private const int Data = 0x6174_6164;

    /// <summary>Plain samples in one channel.</summary>
    private const int OneChannel = 0x0001_0001;

    /// <summary>The 16 bits of a sample, in the upper half of a number.</summary>
    private const int Bits = 0x0010_0000;

    /// <summary>The pitches of the tones in hertz.</summary>
    private static readonly double[] _tones = [659.26, 987.77];

    /// <summary>Creates the sound as a WAV file. The volume is part of it, so it does not touch the volume of the computer.</summary>
    /// <param name="volume">The volume in percent.</param>
    /// <returns>The file.</returns>
    internal static byte[] Create(int volume)
    {
        // The ear hears half the volume at about a quarter of the height of the wave.
        var share = Math.Clamp(volume, 0, NoticeSettings.MaxVolume) / (double)NoticeSettings.MaxVolume;
        var height = Loudest * share * share;
        var size = _tones.Length * ToneLength * SampleSize;
        var file = new byte[HeaderSize + size];
        WriteHeader(file, size);
        var target = file.AsSpan(HeaderSize);
        foreach (var tone in _tones)
        {
            for (var index = 0; index < ToneLength; index++)
            {
                var place = (double)index / ToneLength;
                var shape = Math.Min(1, place / Rise) * Math.Exp(-Fading * place);
                var sample = height * shape * Math.Sin(Math.Tau * tone * index / Rate);
                BinaryPrimitives.WriteInt16LittleEndian(target, (short)sample);
                target = target[SampleSize..];
            }
        }

        return file;
    }

    /// <summary>Writes the header for one channel of 16-bit samples.</summary>
    /// <param name="file">The file.</param>
    /// <param name="size">The bytes of the sound.</param>
    private static void WriteHeader(Span<byte> file, int size)
    {
        ReadOnlySpan<int> parts = [Riff, HeaderSize - Before + size, Wave, Format, FormatSize, OneChannel, Rate, Rate * SampleSize, SampleSize | Bits, Data, size];
        foreach (var part in parts)
        {
            BinaryPrimitives.WriteInt32LittleEndian(file, part);
            file = file[sizeof(int)..];
        }
    }
}
