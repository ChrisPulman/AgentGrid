// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services;

/// <summary>Plays the sound of a notification with what the system has.</summary>
/// <param name="folder">The folder for the sound.</param>
internal sealed partial class SoundPlayer(string folder)
{
    /// <summary>Plays without waiting for the end.</summary>
    private const uint Async = 0x0001;

    /// <summary>Plays nothing when the file is missing.</summary>
    private const uint NoDefault = 0x0002;

    /// <summary>The name is one of a file.</summary>
    private const uint FileName = 0x0002_0000;

    /// <summary>The programs that play sounds on Linux, the newest first.</summary>
    private static readonly string[] _linux = ["pw-play", "paplay", "aplay"];

    /// <summary>The volume of the file, or a negative number when it is not written yet.</summary>
    private int _volume = -1;

    /// <summary>Plays the sound.</summary>
    /// <param name="volume">The volume in percent.</param>
    internal void Play(int volume)
    {
        var path = Path.Combine(folder, "notification.wav");
        try
        {
            if (volume != _volume || !File.Exists(path))
            {
                PrivateFile.Write(path, Chime.Create(volume));
                _volume = volume;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The last sound may still be playing. Its volume is close enough.
            Trace.TraceInformation(exception.Message);
        }

        if (OperatingSystem.IsWindows())
        {
            _ = PlaySoundW(path, 0, Async | NoDefault | FileName);
        }
        else if (OperatingSystem.IsMacOS())
        {
            _ = TryStart("afplay", path);
        }
        else
        {
            _ = Array.Exists(_linux, program => TryStart(program, path));
        }
    }

    /// <summary>Starts a program that plays a file.</summary>
    /// <param name="program">The program.</param>
    /// <param name="path">The file.</param>
    /// <returns>Whether the system has the program.</returns>
    private static bool TryStart(string program, string path)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(program, [path]) { RedirectStandardOutput = true, RedirectStandardError = true });
            return process is not null;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    /// <summary>Plays a sound on Windows.</summary>
    /// <param name="name">The file.</param>
    /// <param name="module">Not used for a file.</param>
    /// <param name="options">How to play it.</param>
    /// <returns>Whether the sound plays.</returns>
    [SupportedOSPlatform("windows")]
    [LibraryImport("winmm.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlaySoundW(string name, nint module, uint options);
}
