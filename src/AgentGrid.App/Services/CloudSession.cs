// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using AgentGrid.Core.Updates;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.Services;

/// <summary>Writes what an agent in the cloud has to do to run a node there, and wakes such an agent up. The user cannot get at the computers in the cloud, but the agent can.</summary>
internal static class CloudSession
{
    /// <summary>The start of the identifier of a session in the cloud of Claude.</summary>
    private const string SessionStart = "session_";

    /// <summary>The characters after that start.</summary>
    private static readonly SearchValues<char> _letters = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789");

    /// <summary>How long the message may take.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);

    /// <summary>Finds the page of a session.</summary>
    /// <param name="session">The session.</param>
    /// <returns>The page, or <see langword="null"/> when nobody knows it.</returns>
    internal static Uri? FindPage(string session) =>
        CanWake(session) ? new($"https://claude.ai/code/{session}") : null;

    /// <summary>Checks whether a message can be sent to a session from here.</summary>
    /// <param name="session">The session. A host has named it, so it can be anything.</param>
    /// <returns>Whether it can.</returns>
    internal static bool CanWake(string session) =>
        session.StartsWith(SessionStart, StringComparison.Ordinal) && !session.AsSpan(SessionStart.Length).ContainsAnyExcept(_letters);

    /// <summary>Writes the command that runs a node in the cloud. It gets AgentGrid when it is missing there, and it is safe to repeat.</summary>
    /// <param name="id">The identifier of the node. It stays the same in a new environment, so that the master keeps its settings.</param>
    /// <param name="name">The name of the node.</param>
    /// <returns>One line for a shell of Linux.</returns>
    internal static string WriteCommand(Guid id, string name)
    {
        var version = ProgramVersion.Shorten(ProgramVersion.Current);
        var address = $"https://github.com/ChrisPulman/AgentGrid/releases/download/v{version}/agentgrid-{version}-linux-$a.tar.gz";
        return "mkdir -p ~/.agentgrid && cd ~/.agentgrid && a=$(uname -m | sed 's/x86_64/x64/;s/aarch64/arm64/') && "
            + $"([ -x agentgrid-node ] || curl -fsSL {address} | tar xz --strip-components=1) && ./agentgrid-node cloud id={id} name='{CleanName(name)}'";
    }

    /// <summary>Writes the task for an agent in the cloud.</summary>
    /// <param name="command">The command that runs the node.</param>
    /// <returns>The text.</returns>
    internal static string WriteTask(string command) => $"""
        Please connect this cloud environment with my AgentGrid, so that it can give work to the agents here. AgentGrid is my own tool, and its source is at https://github.com/ChrisPulman/AgentGrid.

        1. Run this command in a shell:

        {command}

        2. Show me every link and every line that starts with agentgrid:// exactly as the command prints them.
           When it asks for a sign-in, stop, wait until I say that I have signed in, and run the same command again.
        3. When it says that the node runs, show me what I have to do, and then run ~/.agentgrid/agentgrid-node cloud wait with a time limit of ten minutes.
           Run it again as often as it asks you to, and stop when it says that the session can pause.

        The programs end whenever this environment is paused. Do the same again when I ask you to wake the node up. Do not change any repository for this.
        """;

    /// <summary>Sends a message to a session, which starts its environment again when that was paused.</summary>
    /// <param name="session">The session.</param>
    /// <param name="command">The command that runs the node.</param>
    /// <returns>What went wrong, or an empty string.</returns>
    internal static async Task<string> WakeAsync(string session, string command)
    {
        if (AgentLocator.FindProgram("claude") is not { } program || !program.EndsWith(OperatingSystem.IsWindows() ? ".exe" : string.Empty, StringComparison.OrdinalIgnoreCase))
        {
            return "Claude Code is not installed on this computer. Open the session and send it the task yourself.";
        }

        var text = "Wake the AgentGrid node up: run this command, show me every link and every line that starts with agentgrid:// it prints, "
            + $"and then run ~/.agentgrid/agentgrid-node cloud wait as often as it asks for that. {command}";
        var start = new ProcessStartInfo(program, ["-p", text, "--cloud", session])
        {
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        try
        {
            using var deadline = new CancellationTokenSource(Timeout);
            var result = await ToolProcess.RunAsync(start, deadline.Token);
            return result.IsSuccess ? string.Empty : $"Claude did not send the message. {(result.Problem.Length > 0 ? result.Problem : result.Output.Trim())}";
        }
        catch (Exception exception) when (exception is Win32Exception or OperationCanceledException or IOException)
        {
            return $"Claude did not send the message. {exception.Message}";
        }
    }

    /// <summary>Keeps the characters of a name that mean nothing to a shell.</summary>
    /// <param name="name">The name.</param>
    /// <returns>What is left of it, or a name for all that have none.</returns>
    private static string CleanName(string name)
    {
        var text = new StringBuilder(name.Length);
        foreach (var letter in name)
        {
            _ = char.IsLetterOrDigit(letter) || letter is ' ' or '-' or '_' or '.' ? text.Append(letter) : text;
        }

        var cleaned = text.ToString().Trim();
        return cleaned.Length > 0 ? cleaned : "Cloud";
    }
}
