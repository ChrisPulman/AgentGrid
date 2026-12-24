// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.Core.Security;

/// <summary>Writes files that only the current user should read. Several programs may use the same file at the same moment.</summary>
internal static class PrivateFile
{
    /// <summary>Read and write for the owner only.</summary>
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>How often to try what another program prevents at the moment.</summary>
    private const int Attempts = 40;

    /// <summary>The time between two attempts.</summary>
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(25);

    /// <summary>Replaces a file in one step, so that a crash never leaves half of it.</summary>
    /// <param name="path">The file.</param>
    /// <param name="content">The new content.</param>
    internal static void Write(string path, ReadOnlySpan<byte> content)
    {
        var temporary = Prepare(path, content);
        try
        {
            _ = Repeat(() =>
            {
                File.Move(temporary, path, overwrite: true);
                return true;
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            File.Delete(temporary);
            throw;
        }
    }

    /// <summary>Creates a file in one step unless it is there already. When several programs do that together, one of them wins.</summary>
    /// <param name="path">The file.</param>
    /// <param name="content">Its content.</param>
    /// <returns>Whether this call has created it. Another program has done that otherwise.</returns>
    internal static bool TryCreate(string path, ReadOnlySpan<byte> content)
    {
        var temporary = Prepare(path, content);
        try
        {
            Publish(temporary, path);
            return true;
        }
        catch (IOException) when (File.Exists(path))
        {
            return false;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Reads a file while other programs may replace it.</summary>
    /// <param name="path">The file.</param>
    /// <returns>Its content.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static byte[] Read(string path) => Repeat(() =>
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var content = new byte[stream.Length];
        stream.ReadExactly(content);
        return content;
    });

    /// <summary>Creates a folder that only the current user can open.</summary>
    /// <param name="path">The folder.</param>
    internal static void CreateFolder(string path) =>
        _ = OperatingSystem.IsWindows()
            ? Directory.CreateDirectory(path)
            : Directory.CreateDirectory(path, OwnerOnly | UnixFileMode.UserExecute);

    /// <summary>Writes the content next to a file, under a name that no other program uses.</summary>
    /// <param name="path">The file.</param>
    /// <param name="content">The content.</param>
    /// <returns>Where it is.</returns>
    private static string Prepare(string path, ReadOnlySpan<byte> content)
    {
        var temporary = $"{path}.{Path.GetRandomFileName()}.new";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = OwnerOnly;
        }

        using var stream = new FileStream(temporary, options);
        stream.Write(content);
        stream.Flush(flushToDisk: true);
        return temporary;
    }

    /// <summary>Gives a file its name, but never takes the name away from another one.</summary>
    /// <param name="temporary">The file.</param>
    /// <param name="path">The name.</param>
    private static void Publish(string temporary, string path)
    {
        if (OperatingSystem.IsWindows())
        {
            File.Move(temporary, path);
            return;
        }

        try
        {
            // Moving a file replaces another one that appears at the same moment here. A second name for the file never does.
            _ = File.CreateHardLink(path, temporary);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && !File.Exists(path))
        {
            // Some disks do not know second names.
            File.Move(temporary, path);
        }
    }

    /// <summary>Tries something until it works. Windows refuses to touch a file for the moment in which another program uses it.</summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="action">What to do.</param>
    /// <returns>The result. The last refusal is passed on.</returns>
    private static T Repeat<T>(Func<T> action)
    {
        for (var attempt = 1; attempt < Attempts; attempt++)
        {
            try
            {
                return action();
            }
            catch (Exception exception) when (OperatingSystem.IsWindows() && exception is (IOException and not FileNotFoundException) or UnauthorizedAccessException)
            {
                Thread.Sleep(_pause);
            }
        }

        return action();
    }
}
