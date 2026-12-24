// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.App.Services;

/// <summary>Runs commands of the node program, which can ask the operating system for the rights of an administrator.</summary>
internal static class NodeProgram
{
    /// <summary>What to say when the program is missing.</summary>
    internal const string NotFound = "The program agentgrid-node was not found next to AgentGrid or on the search path. Install the full package of AgentGrid.";

    /// <summary>The name of the program.</summary>
    private const string Program = "agentgrid-node";

    /// <summary>Finds the program, first the one that came with this one.</summary>
    /// <returns>The program, or <see langword="null"/> when it is not installed.</returns>
    internal static string? Find()
    {
        var own = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? $"{Program}.exe" : Program);
        return File.Exists(own) ? own : AgentLocator.FindProgram(Program);
    }

    /// <summary>Runs a command.</summary>
    /// <param name="arguments">The command.</param>
    /// <returns>Whether it worked, and what the program said.</returns>
    internal static async Task<(bool IsDone, string Text)> RunAsync(params string[] arguments)
    {
        if (Find() is not { } program)
        {
            return (false, NotFound);
        }

        try
        {
            var start = new ProcessStartInfo(program, arguments) { CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            var result = await Process.RunAndCaptureTextAsync(start).ConfigureAwait(false);
            return (result.ExitStatus.ExitCode == 0, (result.StandardOutput + result.StandardError).Trim());
        }
        catch (Win32Exception exception)
        {
            return (false, exception.Message);
        }
    }
}
