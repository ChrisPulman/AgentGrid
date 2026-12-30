// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Drivers;
using Porta.Pty;

namespace AgentGrid.Engine.Terminals;

/// <summary>Discovers known CLI commands and launches explicit executable profiles.</summary>
internal static class CliLaunch
{
    /// <summary>Maximum arguments accepted in one reviewed profile.</summary>
    private const int MaximumArguments = 64;

    /// <summary>Maximum length of one argument or executable path.</summary>
    private const int MaximumText = 8192;

    /// <summary>Finds available agent commands without executing discovery probes.</summary>
    /// <returns>Profiles whose resolved files can be launched directly.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static CliProfile[] Discover() => Discover(static command => AgentLocator.FindProgram(command, IsExecutable));

    /// <summary>Collects interactive commands without provider protocol flags or credentials.</summary>
    /// <param name="resolve">Finds an executable on this node.</param>
    /// <returns>The available provider profiles.</returns>
    internal static CliProfile[] Discover(Func<string, string?> resolve)
    {
        List<CliProfile> found = [];
        HashSet<string> commands = [with(StringComparer.Ordinal)];
        foreach (var driver in AgentProducts.CreateDrivers())
        {
            if (driver.CommandName.Length > 0)
            {
                _ = commands.Add(driver.CommandName);
            }
        }

        commands.UnionWith(["cursor-agent", "gemini", "hermes"]);
        foreach (var command in commands)
        {
            if (resolve(command) is { } executable && IsExecutable(executable))
            {
                found.Add(new(command, Path.GetFullPath(executable), []));
            }
        }

        return [.. found];
    }

    /// <summary>Constructs a direct executable request using a separately authorized terminal scope.</summary>
    /// <param name="profile">The reviewed executable and arguments.</param>
    /// <param name="request">The authorized working directory and dimensions.</param>
    /// <returns>The PTY options without a command interpreter.</returns>
    /// <exception cref="InvalidOperationException">The profile or executable cannot be used directly.</exception>
    internal static PtyOptions Options(CliProfile profile, TerminalRequest request)
    {
        Validate(profile);
        var executable = Path.IsPathFullyQualified(profile.Executable)
            ? profile.Executable
            : AgentLocator.FindProgram(profile.Executable, IsExecutable);
        if (executable is null || !IsExecutable(executable))
        {
            throw new InvalidOperationException("Choose an installed native executable or executable Unix script. Windows batch and PowerShell shims require an explicit interpreter profile.");
        }

        return new() { Name = "xterm-256color", App = Path.GetFullPath(executable), CommandLine = [.. profile.Arguments], Cwd = request.Folder, Cols = request.Columns, Rows = request.Rows };
    }

    /// <summary>Checks that a file supports direct execution on this platform.</summary>
    /// <param name="path">Resolved executable.</param>
    /// <returns>Whether direct execution is supported.</returns>
    internal static bool IsExecutable(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        if (OperatingSystem.IsWindows())
        {
            return Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase);
        }

        const UnixFileMode executable = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        return (File.GetUnixFileMode(path) & executable) != UnixFileMode.None;
    }

    /// <summary>Checks profile bounds and rejects embedded shell command syntax in the executable.</summary>
    /// <param name="profile">The proposed profile.</param>
    /// <exception cref="InvalidOperationException">A field is absent, oversized or malformed.</exception>
    private static void Validate(CliProfile profile)
    {
        const int maximumName = 80;
        if (!Text(profile.Name, maximumName) || !Text(profile.Executable, MaximumText)
            || profile.Arguments is null or { Length: > MaximumArguments })
        {
            throw new InvalidOperationException("Choose a profile name, one executable and up to 64 arguments.");
        }

        if (!Path.IsPathFullyQualified(profile.Executable) && !IsCommand(profile.Executable))
        {
            throw new InvalidOperationException("Use an absolute executable path or a single command name.");
        }

        ValidateArguments(profile.Arguments);
    }

    /// <summary>Checks every literal argument before creating a process.</summary>
    /// <param name="arguments">The bounded argument list.</param>
    /// <exception cref="InvalidOperationException">An argument is invalid.</exception>
    private static void ValidateArguments(string[] arguments)
    {
        foreach (var argument in arguments)
        {
            if (argument is null || argument.Length > MaximumText || HasControl(argument))
            {
                throw new InvalidOperationException("CLI arguments must be individual strings without control characters.");
            }
        }
    }

    /// <summary>Accepts only a literal command name when searching the owner's path.</summary>
    /// <param name="command">Executable basename.</param>
    /// <returns>Whether the basename can be searched.</returns>
    private static bool IsCommand(string command)
    {
        foreach (var value in command)
        {
            if (!char.IsAsciiLetterOrDigit(value) && value is not '-' and not '_' and not '.')
            {
                return false;
            }
        }

        return command is not "." and not "..";
    }

    /// <summary>Checks one required profile field.</summary>
    /// <param name="text">Field value.</param>
    /// <param name="maximum">Maximum UTF-16 length.</param>
    /// <returns>Whether the required field is usable.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Text(string? text, int maximum) => !string.IsNullOrWhiteSpace(text) && text.Length <= maximum && !HasControl(text);

    /// <summary>Rejects terminal and command delimiters that cannot be represented as ordinary profile fields.</summary>
    /// <param name="text">Field value.</param>
    /// <returns>Whether a control character is present.</returns>
    private static bool HasControl(string text)
    {
        foreach (var value in text)
        {
            if (char.IsControl(value))
            {
                return true;
            }
        }

        return false;
    }
}
