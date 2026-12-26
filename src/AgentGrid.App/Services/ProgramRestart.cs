// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using AgentGrid.Core;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Updates;

namespace AgentGrid.App.Services;

/// <summary>Knows when this program has to make room for another version of itself.</summary>
/// <param name="isReplaced">Says whether another version is in the place of this program.</param>
/// <param name="canRestart">Says whether nobody uses this program at the moment.</param>
internal sealed class ProgramRestart(Func<bool> isReplaced, Func<bool> canRestart)
{
    /// <summary>The argument for a program that takes over from one whose window was out of the way.</summary>
    internal const string Minimized = "--minimized";

    /// <summary>The argument that starts the program without its window.</summary>
    internal const string Background = "--background";

    /// <summary>The argument for a program without a window that starts the real one and looks after it.</summary>
    internal const string Watch = "watch";

    /// <summary>How often a version may crash before nobody starts it any more. It has gone back to the old one before that, when it can.</summary>
    private const int MaxAttempts = 6;

    /// <summary>How often to look at a new version, which is a little longer than it needs to prove itself.</summary>
    private const int MaxLooks = 60;

    /// <summary>How often to look for the node that the service starts.</summary>
    private const int MaxWaits = 10;

    /// <summary>How often to look for another version.</summary>
    private static readonly TimeSpan _interval = TimeSpan.FromSeconds(2);

    /// <summary>The path of this program. Linux forgets it once another file has its place, so it is read at the start.</summary>
    private static readonly string _path = Environment.ProcessPath!;

    /// <summary>Ends when the program has to stop and start again.</summary>
    private readonly TaskCompletionSource _requested = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Whether the user had begun something when they asked for the other version, or <see langword="null"/> when they have not asked.</summary>
    private bool? _hadDraft;

    /// <summary>Gets the path of this program.</summary>
    public static string Program => _path;

    /// <summary>Gets a task that ends when the program has to stop and start again.</summary>
    public Task Requested => _requested.Task;

    /// <summary>Gets a value indicating whether the user has asked for the other version.</summary>
    public bool IsAsked { get; private set; }

    /// <summary>Gets a value indicating whether another version is in the place of this program.</summary>
    public bool IsReplaced => isReplaced();

    /// <summary>Reads how the program shows its window.</summary>
    /// <param name="args">The command line.</param>
    /// <returns>The argument, or an empty string for the usual way.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string ReadMode(string[] args) => args is [Minimized or Background] ? args[0] : string.Empty;

    /// <summary>Lets the service start the node first when it has just installed this version. Only the service can replace the programs again.</summary>
    /// <param name="folder">The program folder.</param>
    internal static void WaitForService(ProgramFolder folder)
    {
        for (var wait = 0; wait < MaxWaits && folder.IsOnTrial && !NodeHost.IsRunning(AgentGridPaths.Node) && !folder.CanChange(); wait++)
        {
            Thread.Sleep(_interval);
        }
    }

    /// <summary>Starts the program that is in the place of this one now, and something that looks after it. Both outlive this one.</summary>
    /// <param name="mode">How the program shows its window: an argument of the command line, or an empty string for the usual way.</param>
    internal static void StartNext(string mode)
    {
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            using var process = TryStart(mode.Length > 0 ? [Watch, mode] : [Watch]);
            if (process is not null)
            {
                return;
            }

            Thread.Sleep(_interval);
        }
    }

    /// <summary>Starts the program, and starts it again when a new version crashes. Such a version counts its starts and goes back to the old one in the end.</summary>
    /// <param name="folder">The program folder.</param>
    /// <param name="mode">How the program shows its window: an argument of the command line, or an empty string for the usual way.</param>
    internal static void Run(ProgramFolder folder, string mode)
    {
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            if (!HasCrashed(folder, mode))
            {
                return;
            }

            Thread.Sleep(_interval);
        }

        if (folder.IsOnTrial)
        {
            // Another program runs the node and looks after the version. It does not see this by itself.
            Trial.BlameApp(AgentGridPaths.Node);
        }
    }

    /// <summary>Asks the program to start again.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Request() => _ = _requested.TrySetResult();

    /// <summary>Starts the program again because the user wants that. It does not matter then that they use the window.</summary>
    internal void Ask()
    {
        IsAsked = true;
        Request();
    }

    /// <summary>Checks whether the window may close now. Nobody loses what they have begun after they asked for the other version, or when they did not ask.</summary>
    /// <param name="presence">Knows whether somebody uses the window.</param>
    /// <returns>Whether it may.</returns>
    internal bool CanStop(Presence presence)
    {
        if (!IsAsked)
        {
            return presence.IsAway;
        }

        _hadDraft ??= presence.HasDraft();
        return _hadDraft.Value || !presence.HasDraft();
    }

    /// <summary>Waits until another version is there.</summary>
    /// <param name="replaced">Ends when the node inside this program has to make room, or never when another program runs the node.</param>
    /// <param name="isEmbedded">Whether the node runs inside this program. It knows then when its agents have finished.</param>
    /// <param name="onReplaced">Called when another version is in the place of this program.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>A task that ends when the program has to start again.</returns>
    internal async Task WatchAsync(Task replaced, bool isEmbedded, Action onReplaced, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_interval);
        var isKnown = false;
        while (!_requested.Task.IsCompleted && await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(true))
        {
            var isOther = isReplaced();
            if (isOther && !isKnown)
            {
                isKnown = true;
                onReplaced();
            }

            if (replaced.IsCompleted || (isOther && !isEmbedded && canRestart()))
            {
                Request();
            }
        }
    }

    /// <summary>Starts the program. It outlives this one.</summary>
    /// <param name="args">Its arguments.</param>
    /// <returns>The program, or <see langword="null"/> when it cannot start at the moment.</returns>
    private static Process? TryStart(string[] args)
    {
        try
        {
            return Process.Start(new ProcessStartInfo(_path, args) { StartDetached = true });
        }
        catch (Win32Exception exception)
        {
            // A virus scanner may still look at the new file.
            Trace.TraceError(exception.Message);
            return null;
        }
    }

    /// <summary>Starts the program, and looks at it for as long as its version has to prove itself.</summary>
    /// <param name="folder">The program folder.</param>
    /// <param name="mode">How the program shows its window: an argument of the command line, or an empty string for the usual way.</param>
    /// <returns>Whether it has crashed, or did not start.</returns>
    private static bool HasCrashed(ProgramFolder folder, string mode)
    {
        using var process = TryStart(mode.Length > 0 ? [mode] : []);
        if (process is null)
        {
            return true;
        }

        for (var look = 0; look < MaxLooks && folder.IsOnTrial; look++)
        {
            if (process.WaitForExit(_interval))
            {
                return process.WaitForExitStatus().ExitCode != 0 && folder.IsOnTrial;
            }
        }

        return false;
    }
}
