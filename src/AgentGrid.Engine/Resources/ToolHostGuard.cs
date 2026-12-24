// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;

namespace AgentGrid.Engine.Resources;

/// <summary>Keeps a host awake with a tool of the operating system, for as long as the tool runs.</summary>
/// <param name="plan">Lists the commands to try, the best first.</param>
internal sealed class ToolHostGuard(Func<HostNeeds, string[][]> plan) : IHostGuard
{
    /// <summary>The tool that runs, or <see langword="null"/> when none is needed or none works.</summary>
    private Process? _tool;

    /// <summary>What the host needs.</summary>
    private HostNeeds _needs;

    /// <summary>The commands for these needs.</summary>
    private string[][] _commands = [];

    /// <summary>The command to try next.</summary>
    private int _next;

    /// <inheritdoc/>
    public bool IsHeld => _tool is { HasExited: false };

    /// <inheritdoc/>
    public void Dispose()
    {
        End(_tool);
        _tool = null;
    }

    /// <inheritdoc/>
    public void Hold(HostNeeds needs)
    {
        if (needs != _needs)
        {
            _needs = needs;
            _commands = needs == HostNeeds.None ? [] : plan(needs);
            _next = 0;
        }
        else if (_tool is null or { HasExited: false })
        {
            return;
        }

        // The new tool starts before the old one ends, so there is no gap.
        var old = _tool;
        _tool = StartNext();
        End(old);
    }

    /// <summary>Starts a tool.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The tool, or <see langword="null"/> when this system does not have it.</returns>
    private static Process? Start(string[] command)
    {
        // The output says why a lock was refused. Nobody reads it, but it must not end up in the terminal of the node.
        var start = new ProcessStartInfo(command[0], command[1..]) { CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        try
        {
            return Process.Start(start);
        }
        catch (Win32Exception exception)
        {
            Debug.WriteLine(exception.Message);
            return null;
        }
    }

    /// <summary>Ends a tool and what it started.</summary>
    /// <param name="tool">The tool.</param>
    private static void End(Process? tool)
    {
        if (tool is null)
        {
            return;
        }

        using (tool)
        {
            if (!tool.HasExited)
            {
                tool.Kill(entireProcessTree: true);
            }
        }
    }

    /// <summary>Starts the next command that this system has.</summary>
    /// <returns>The tool, or <see langword="null"/> when no command is left.</returns>
    private Process? StartNext()
    {
        while (_next < _commands.Length)
        {
            _next++;
            if (Start(_commands[_next - 1]) is { } tool)
            {
                return tool;
            }
        }

        return null;
    }
}
