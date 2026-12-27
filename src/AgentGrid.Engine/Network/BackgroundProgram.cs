// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Engine.Network;

/// <summary>Starts programs on Linux that go on after the one that started them has ended.</summary>
internal static class BackgroundProgram
{
    /// <summary>Starts a program apart from the terminal. The first argument is the file for its output, and the others are the program and its arguments.</summary>
    private const string Script = "log=\"$1\"; shift; setsid nohup \"$@\" </dev/null >>\"$log\" 2>&1 &";

    /// <summary>Starts a program.</summary>
    /// <param name="log">The file that receives its output.</param>
    /// <param name="program">The program and its arguments.</param>
    /// <returns>A task that ends when it is started.</returns>
    /// <exception cref="InvalidOperationException">It cannot be started.</exception>
    internal static async Task StartAsync(string log, params string[] program)
    {
        var start = new ProcessStartInfo("/bin/sh", ["-c", Script, "sh", log, .. program]) { RedirectStandardOutput = true, RedirectStandardError = true };
        _ = (await ToolProcess.RunAsync(start, CancellationToken.None).ConfigureAwait(false)).Require();
    }
}
