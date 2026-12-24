// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace AgentGrid.App.Services;

/// <summary>Knows when this program has to make room for another version of itself.</summary>
/// <param name="isReplaced">Says whether another version is in the place of this program.</param>
/// <param name="canRestart">Says whether nobody uses this program at the moment.</param>
internal sealed class ProgramRestart(Func<bool> isReplaced, Func<bool> canRestart)
{
    /// <summary>The argument for a program that takes over from one whose window was out of the way.</summary>
    internal const string Minimized = "--minimized";

    /// <summary>How often a version may crash before nobody starts it any more. It has gone back to the old one before that, when it can.</summary>
    private const int MaxAttempts = 6;

    /// <summary>How long a program has to run until it is clear that it starts here.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(30);

    /// <summary>How often to look for another version.</summary>
    private static readonly TimeSpan _interval = TimeSpan.FromSeconds(2);

    /// <summary>The path of this program. Linux forgets it once another file has its place, so it is read at the start.</summary>
    private static readonly string _path = Environment.ProcessPath!;

    /// <summary>Ends when the program has to stop and start again.</summary>
    private readonly TaskCompletionSource _requested = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets the path of this program.</summary>
    public static string Program => _path;

    /// <summary>Gets a task that ends when the program has to stop and start again.</summary>
    public Task Requested => _requested.Task;

    /// <summary>Gets a value indicating whether another version is in the place of this program.</summary>
    public bool IsReplaced => isReplaced();

    /// <summary>Starts the program that is in the place of this one now, and stays until it is clear that it runs here. Nobody else would start it again after a crash.</summary>
    /// <param name="isOnTrial">Says whether the version still has to show that it works. Such a version counts its starts and goes back to the old one in the end.</param>
    /// <param name="isMinimized">Whether its window stays out of the way.</param>
    internal static void Run(Func<bool> isOnTrial, bool isMinimized)
    {
        for (var attempt = 0; attempt < MaxAttempts && HasCrashed(isMinimized) && isOnTrial(); attempt++)
        {
            Thread.Sleep(_interval);
        }
    }

    /// <summary>Asks the program to start again.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Request() => _ = _requested.TrySetResult();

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
    /// <param name="isMinimized">Whether its window stays out of the way.</param>
    /// <returns>Whether it has ended with an error soon after that.</returns>
    private static bool HasCrashed(bool isMinimized)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(_path, isMinimized ? [Minimized] : []) { StartDetached = true })!;
            return process.WaitForExit(_patience) && process.WaitForExitStatus().ExitCode != 0;
        }
        catch (Win32Exception exception)
        {
            // A virus scanner may still look at the new file.
            Trace.TraceError(exception.Message);
            return true;
        }
    }
}
