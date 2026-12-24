// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace AgentGrid.Node.Service;

/// <summary>Runs a command of this program with the rights of an administrator. Windows asks the user first.</summary>
[SupportedOSPlatform("windows")]
internal static class Elevation
{
    /// <summary>The pointer-sized fields of a request on a 64-bit system.</summary>
    private const int Fields = 14;

    /// <summary>Asks for the process, so that its end can be awaited. The number belongs in the upper half of its field.</summary>
    private const long KeepProcess = 0x40L << 32;

    /// <summary>The field that says what to do with the program.</summary>
    private const int VerbField = 2;

    /// <summary>The field with the program.</summary>
    private const int ProgramField = 3;

    /// <summary>The field with the command.</summary>
    private const int CommandField = 4;

    /// <summary>The field that receives the process.</summary>
    private const int ProcessField = 13;

    /// <summary>Waits without a limit.</summary>
    private const uint Forever = uint.MaxValue;

    /// <summary>Runs a command and waits for its end.</summary>
    /// <param name="command">The command. It consists of words without spaces or quotes.</param>
    /// <param name="output">Receives a message when it does not work.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> RunAsync(string command, TextWriter output)
    {
        try
        {
            using var process = Start(Environment.ProcessPath!, command);
            _ = await Task.Run(() => NativeMethods.WaitForSingleObject(process, Forever)).ConfigureAwait(false);
            var isDone = NativeMethods.GetExitCodeProcess(process, out var code) && code == 0;
            if (!isDone)
            {
                await output.WriteLineAsync($"It did not work. To see why, start a terminal as administrator and run: agentgrid-node {command}").ConfigureAwait(false);
            }

            return isDone ? 0 : 1;
        }
        catch (Win32Exception exception)
        {
            await output.WriteLineAsync($"Windows did not give the rights of an administrator: {exception.Message}").ConfigureAwait(false);
            return 1;
        }
    }

    /// <summary>Starts a program. It is always this program with its full path, so Windows never has to search for it.</summary>
    /// <param name="program">The program.</param>
    /// <param name="command">The command.</param>
    /// <returns>The process.</returns>
    /// <exception cref="Win32Exception">The user said no, or Windows refused.</exception>
    private static SafeProcessHandle Start(string program, string command)
    {
        Span<nint> request = stackalloc nint[Fields];
        request.Clear();
        request[0] = unchecked((nint)KeepProcess) | (Fields * nint.Size);
        request[VerbField] = Marshal.StringToHGlobalUni("runas");
        request[ProgramField] = Marshal.StringToHGlobalUni(program);
        request[CommandField] = Marshal.StringToHGlobalUni(command);
        try
        {
            return NativeMethods.ShellExecuteExW(ref request[0]) ? new(request[ProcessField], ownsHandle: true) : throw new Win32Exception();
        }
        finally
        {
            Marshal.FreeHGlobal(request[VerbField]);
            Marshal.FreeHGlobal(request[ProgramField]);
            Marshal.FreeHGlobal(request[CommandField]);
        }
    }
}
