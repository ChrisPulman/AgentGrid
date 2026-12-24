// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;

namespace AgentGrid.Engine.Updates;

/// <summary>Repeats what the system refuses at first. A virus scanner holds on to a new program for a moment, and so does a program that is just ending.</summary>
internal static class Persistence
{
    /// <summary>The most attempts.</summary>
    private const int Attempts = 60;

    /// <summary>The time between two attempts.</summary>
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(250);

    /// <summary>Tries something until it works.</summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="attempt">What to do.</param>
    /// <param name="cancellationToken">Stops the attempts.</param>
    /// <returns>The result. The last refusal is passed on.</returns>
    internal static async Task<T> RunAsync<T>(Func<Task<T>> attempt, CancellationToken cancellationToken)
    {
        for (var count = 1; count < Attempts; count++)
        {
            try
            {
                return await attempt().ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is (IOException and not FileNotFoundException) or UnauthorizedAccessException or Win32Exception)
            {
                await Task.Delay(_pause, cancellationToken).ConfigureAwait(false);
            }
        }

        return await attempt().ConfigureAwait(false);
    }
}
