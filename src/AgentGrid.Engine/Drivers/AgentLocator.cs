// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Drivers;

/// <summary>Finds the agents installed on this machine.</summary>
internal static class AgentLocator
{
    /// <summary>The characters of the identifier to keep.</summary>
    private const int IdLength = 12;

    /// <summary>The endings an executable can have on Windows, in the order they are preferred.</summary>
    private static readonly string[] _windowsEndings = [".exe", ".cmd"];

    /// <summary>The only ending on other systems.</summary>
    private static readonly string[] _unixEndings = [string.Empty];

    /// <summary>Finds the agents the owner lets this host use.</summary>
    /// <param name="settings">The owner's settings.</param>
    /// <param name="drivers">The supported products.</param>
    /// <returns>The agents.</returns>
    internal static List<AgentSpec> Find(NodeSettings settings, IAgentDriver[] drivers)
    {
        var found = FindAll(settings, drivers);
        _ = found.RemoveAll(agent => settings.DisabledAgents.Contains(agent.Id));
        return found;
    }

    /// <summary>Finds every agent on the search path and those the owner added, including the ones that are turned off.</summary>
    /// <param name="settings">The owner's settings.</param>
    /// <param name="drivers">The supported products.</param>
    /// <returns>The agents.</returns>
    internal static List<AgentSpec> FindAll(NodeSettings settings, IAgentDriver[] drivers)
    {
        var found = new List<AgentSpec>();
        var folders = GetFolders();
        foreach (var driver in drivers)
        {
            AddInstalled(found, driver, folders);
        }

        foreach (var agent in settings.Agents)
        {
            var name = agent.Name.Length > 0 ? agent.Name : agent.Kind.ToString();
            var identity = agent.IsAccountProfile
                ? $"{name}|{agent.Environment.GetValueOrDefault(AgentProducts.GetHomeVariable(agent.Kind))}"
                : name;
            found.Add(new(CreateId(agent.Kind, agent.Path, identity), agent.Kind, name, agent.Path, agent.Environment)
            {
                Arguments = agent.Arguments,
                Cloud = agent.Cloud,
                IsAccountProfile = agent.IsAccountProfile,
            });
        }

        return found;
    }

    /// <summary>Finds a program on this machine.</summary>
    /// <param name="command">Its name without a file ending.</param>
    /// <returns>The file, or <see langword="null"/> when it is not installed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string? FindProgram(string command) => FindProgram(command, static _ => true);

    /// <summary>Finds the first compatible program, skipping unsupported shims.</summary>
    /// <param name="command">The program name.</param>
    /// <param name="accept">Tests compatibility with the intended launcher.</param>
    /// <returns>The first compatible program path.</returns>
    internal static string? FindProgram(string command, Func<string, bool> accept)
    {
        foreach (var folder in GetFolders())
        {
            if (FindIn(folder, command) is { } path && accept(path))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>Follows links, so that one installation is not listed twice.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The final file.</returns>
    internal static string Resolve(string path)
    {
        try
        {
            return File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return path;
        }
    }

    /// <summary>Lists the folders to search. Services often get a short search path, so usual install folders are added.</summary>
    /// <returns>The folders.</returns>
    private static List<string> GetFolders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        List<string> folders = [];
        AddPath(folders, Environment.GetEnvironmentVariable("PATH"));
        folders.Add(Path.Combine(home, ".local", "bin"));
        folders.Add(Path.Combine(home, ".claude", "local"));
        folders.Add(Path.Combine(home, ".opencode", "bin"));
        folders.Add(Path.Combine(home, ".grok", "bin"));
        if (OperatingSystem.IsWindows())
        {
            // A program that was installed after this one started is only in the saved search paths.
            AddPath(folders, Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User));
            AddPath(folders, Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine));
            folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links"));
            folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"));
            folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin"));
        }
        else
        {
            folders.Add("/usr/local/bin");
            folders.Add("/opt/homebrew/bin");
            folders.Add(Path.Combine(home, ".npm-global", "bin"));
        }

        return folders;
    }

    /// <summary>Adds the folders of a search path.</summary>
    /// <param name="folders">The folders.</param>
    /// <param name="path">The search path.</param>
    private static void AddPath(List<string> folders, string? path)
    {
        foreach (var folder in (path ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!folders.Contains(folder))
            {
                folders.Add(folder);
            }
        }
    }

    /// <summary>Adds each distinct installation of a product.</summary>
    /// <param name="found">The agents found so far.</param>
    /// <param name="driver">The product.</param>
    /// <param name="folders">The folders to search.</param>
    private static void AddInstalled(List<AgentSpec> found, IAgentDriver driver, List<string> folders)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var targets = new HashSet<string>(comparer);
        if (driver.CommandName.Length == 0)
        {
            return;
        }

        foreach (var folder in folders)
        {
            if (FindIn(folder, driver.CommandName) is not { } path || !targets.Add(Resolve(path)))
            {
                continue;
            }

            var name = targets.Count == 1 ? driver.Kind.ToString() : $"{driver.Kind} ({folder})";
            found.Add(new(CreateId(driver.Kind, path, string.Empty), driver.Kind, name, path, new Dictionary<string, string>()));
        }
    }

    /// <summary>Finds a command in a folder.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="command">The command.</param>
    /// <returns>The file, or <see langword="null"/> when it is not there.</returns>
    private static string? FindIn(string folder, string command)
    {
        foreach (var ending in OperatingSystem.IsWindows() ? _windowsEndings : _unixEndings)
        {
            var path = Path.Combine(folder, command + ending);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>Creates an identifier that stays the same while the agent stays where it is.</summary>
    /// <param name="kind">The product.</param>
    /// <param name="path">The file.</param>
    /// <param name="name">The owner's name for it.</param>
    /// <returns>The identifier.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string CreateId(AgentKind kind, string path, string name) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{kind}|{path}|{name}")))[..IdLength];
}
