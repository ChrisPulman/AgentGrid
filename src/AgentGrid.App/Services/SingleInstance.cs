// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services;

/// <summary>Makes sure that a user runs the program once. A second start shows the window of the first one, which may be hidden.</summary>
internal sealed partial class SingleInstance : IDisposable
{
    /// <summary>Asks the running program to show its window.</summary>
    private const byte Show = 1;

    /// <summary>Lets every program come to the front.</summary>
    private const int AnyProcess = -1;

    /// <summary>The length of the name of the connection. Some systems allow only short names.</summary>
    private const int NameLength = 16;

    /// <summary>How often to try. The first program may just be closing.</summary>
    private const int MaxAttempts = 20;

    /// <summary>How long to wait for the running program each time.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromMilliseconds(500);

    /// <summary>The name of the connection.</summary>
    private readonly string _name;

    /// <summary>The file that shows the program is running, or <see langword="null"/> when it cannot be used.</summary>
    private readonly FileStream? _lock;

    /// <summary>Ends the wait for other starts.</summary>
    private readonly CancellationTokenSource _ending = new();

    /// <summary>Initializes a new instance of the <see cref="SingleInstance"/> class.</summary>
    /// <param name="name">The name of the connection.</param>
    /// <param name="file">The file that shows the program is running.</param>
    private SingleInstance(string name, FileStream? file) => (_name, _lock) = (name, file);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => Release();

    /// <summary>Starts to be the program that runs, or calls the one that runs already.</summary>
    /// <param name="folder">The folder of the master. Each folder has a program of its own.</param>
    /// <param name="shows">Whether the running program shows its window.</param>
    /// <returns>The instance, or <see langword="null"/> when another program does the work.</returns>
    internal static SingleInstance? TryOpen(string folder, bool shows)
    {
        var name = $"agentgrid-{Secrets.Hash(folder)[..NameLength]}";
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            if (TryLock(folder) is { } file)
            {
                return new(name, file);
            }

            if (TryCall(name, shows))
            {
                return null;
            }
        }

        // The other program does not answer. The user still gets a window.
        return new(name, null);
    }

    /// <summary>Lets the next start of the program do the work.</summary>
    internal void Release()
    {
        if (_ending.IsCancellationRequested)
        {
            return;
        }

        _ending.Cancel();
        _ending.Dispose();
        _lock?.Dispose();
    }

    /// <summary>Listens for other starts until the program ends.</summary>
    /// <param name="onShow">Shows the window.</param>
    /// <returns>The work.</returns>
    internal async Task ListenAsync(Action onShow)
    {
        var token = _ending.Token;
        var message = new byte[1];
        while (!token.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(_name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                if (await pipe.ReadAsync(message, token).ConfigureAwait(false) > 0 && message[0] == Show)
                {
                    onShow();
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The other side has gone, or the name is still in use for a moment.
                await Task.Delay(_patience, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Takes the file that shows the program is running.</summary>
    /// <param name="folder">The folder of the master.</param>
    /// <returns>The file, or <see langword="null"/> when another program has it.</returns>
    private static FileStream? TryLock(string folder)
    {
        try
        {
            PrivateFile.CreateFolder(folder);
            return new(Path.Combine(folder, "app.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Calls the program that runs already.</summary>
    /// <param name="name">The name of the connection.</param>
    /// <param name="shows">Whether it shows its window.</param>
    /// <returns>Whether it has answered.</returns>
    private static bool TryCall(string name, bool shows)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(_patience);
            if (shows && OperatingSystem.IsWindows())
            {
                // Only the program that the user has just started may bring a window to the front.
                _ = AllowSetForegroundWindow(AnyProcess);
            }

            pipe.WriteByte(shows ? Show : (byte)0);
            return true;
        }
        catch (Exception exception) when (exception is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Lets another program bring its window to the front.</summary>
    /// <param name="processId">The program.</param>
    /// <returns>Whether it may.</returns>
    [SupportedOSPlatform("windows")]
    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);
}
