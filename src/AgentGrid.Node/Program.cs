// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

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
        try
        {
            return await NodeCommands.RunAsync(args, output).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException
            or System.Net.Sockets.SocketException or System.ComponentModel.Win32Exception or System.Security.Authentication.AuthenticationException)
        {
            await output.WriteLineAsync(exception.Message).ConfigureAwait(false);
            return Failure;
        }
    }
}
