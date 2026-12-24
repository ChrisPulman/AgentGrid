// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Node.Service;

namespace AgentGrid.Node;

/// <summary>Starts the node or runs one of its commands.</summary>
internal static class Program
{
    /// <summary>The exit code of a command that failed.</summary>
    private const int Failure = 1;

    /// <summary>Runs a command.</summary>
    /// <param name="args">The command and its options.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> Main(string[] args)
    {
        await using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };

        // Nobody sees the output of a node that the service started, so its last words go to the event log.
        var hasLog = OperatingSystem.IsWindows() && args is ["run", NodeRunner.Wait or NodeRunner.Away];
        if (hasLog)
        {
            AppDomain.CurrentDomain.UnhandledException += static (_, problem) => Log($"{problem.ExceptionObject}");
        }

        try
        {
            return await NodeCommands.RunAsync(args, output).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            await output.WriteLineAsync(exception.Message).ConfigureAwait(false);
            if (hasLog)
            {
                Log(exception.Message);
            }

            return Failure;
        }
    }

    /// <summary>Writes to the event log of Windows.</summary>
    /// <param name="message">What happened.</param>
    private static void Log(string message)
    {
        if (OperatingSystem.IsWindows())
        {
            ServiceLog.Warn(message);
        }
    }

    /// <summary>Checks whether the message of an exception is enough, because it is not a mistake in this program.</summary>
    /// <param name="exception">The exception.</param>
    /// <returns>Whether it is.</returns>
    private static bool IsExpected(Exception exception) => exception is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException
        or System.Net.Sockets.SocketException or System.ComponentModel.Win32Exception
        or System.Security.Authentication.AuthenticationException or System.Security.Cryptography.CryptographicException;
}
