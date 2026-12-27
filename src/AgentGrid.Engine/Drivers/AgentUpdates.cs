// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Updates;

namespace AgentGrid.Engine.Drivers;

/// <summary>Finds newer versions of installed agents and who can install them. It changes nothing.</summary>
internal static class AgentUpdates
{
    /// <summary>The folder that npm keeps programs in.</summary>
    private const string NpmFolder = "npm";

    /// <summary>The folder in which Homebrew keeps programs that their makers have built.</summary>
    private const string CaskFolder = "/Caskroom/";

    /// <summary>The folder in which it keeps the other ones.</summary>
    private const string FormulaFolder = "/Cellar/";

    /// <summary>How long a package manager may take.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    /// <summary>Looks for a newer version. An agent that always updates itself is left out.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="version">Its version.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The newer version.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<AgentUpdate> FindAsync(AgentSpec agent, string version, CancellationToken cancellationToken) =>
        FindAsync(agent, version, AgentUpdateTools.Local, cancellationToken);

    /// <summary>Looks for a newer version.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="version">Its version.</param>
    /// <param name="tools">What to look with.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The newer version.</returns>
    internal static async Task<AgentUpdate> FindAsync(AgentSpec agent, string version, AgentUpdateTools tools, CancellationToken cancellationToken)
    {
        if (AgentPackages.Find(agent.Kind) is not { LatestPage.Length: > 0 } package || version.Length == 0)
        {
            return AgentUpdate.None;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Patience);
        try
        {
            var update = await ChooseAsync(package, agent, version, tools, limit.Token).ConfigureAwait(false);
            return ReleaseVersion.IsNewer(update.Version, version) ? update : AgentUpdate.None;
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or InvalidOperationException or HttpRequestException or JsonException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // Without a network, nobody knows. The next search asks again.
            Debug.WriteLine(exception.Message);
            return AgentUpdate.None;
        }
    }

    /// <summary>Reads the newest version from the words of a package manager.</summary>
    /// <param name="text">What it wrote.</param>
    /// <param name="marker">What stands in the line about the agent before its versions.</param>
    /// <param name="version">The version of the agent.</param>
    /// <returns>The newer version, an empty string when there is none, or null when this package manager has not installed the agent.</returns>
    internal static string? Read(string text, string marker, string version)
    {
        string? found = null;
        foreach (var line in text.AsSpan().EnumerateLines())
        {
            var start = line.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                continue;
            }

            // The line names the installed version first. Another one there means that this agent was installed in another way.
            var rest = line[(start + marker.Length)..];
            var first = AgentVersion.Parse(rest);
            if (first != version)
            {
                continue;
            }

            var last = AgentVersion.Parse(rest[(rest.IndexOf(first, StringComparison.Ordinal) + first.Length)..]);
            if (ReleaseVersion.IsNewer(last, version))
            {
                return last;
            }

            found = string.Empty;
        }

        return found;
    }

    /// <summary>Reads the newest version from what a maker publishes: a description with a version, or only the version.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The version, or an empty string.</returns>
    /// <exception cref="JsonException">The description is broken.</exception>
    internal static string ReadLatest(string text)
    {
        if (!text.AsSpan().TrimStart().StartsWith("{"))
        {
            return AgentVersion.Parse(text);
        }

        using var description = JsonDocument.Parse(text);
        return description.RootElement.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.String
            ? AgentVersion.Parse(version.GetString())
            : string.Empty;
    }

    /// <summary>Finds the newest version where the agent came from.</summary>
    /// <param name="package">How its maker publishes it.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="version">Its version.</param>
    /// <param name="tools">What to look with.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The newest version and who installs it.</returns>
    private static async Task<AgentUpdate> ChooseAsync(AgentPackage package, AgentSpec agent, string version, AgentUpdateTools tools, CancellationToken cancellationToken)
    {
        var path = AgentLocator.Resolve(agent.Path);
        if ((FindToken(path, CaskFolder) ?? FindToken(path, FormulaFolder)) is { } token)
        {
            return await AskBrewAsync(token, path.Contains(CaskFolder, StringComparison.Ordinal), version, tools, cancellationToken).ConfigureAwait(false);
        }

        var isFromNpm = package.NpmName.Length > 0 && IsFromNpm(package, agent.Path);
        if (!isFromNpm && await AskWingetAsync(package, path, version, tools, cancellationToken).ConfigureAwait(false) is { } offer)
        {
            return offer;
        }

        var latest = ReadLatest(await tools.Load(new(package.LatestPage), cancellationToken).ConfigureAwait(false));
        if (!tools.CanWrite(Path.GetDirectoryName(path) ?? path))
        {
            // The package manager of the system or an administrator has installed it for everybody.
            return new(latest, string.Empty);
        }

        if (!isFromNpm)
        {
            return Create(latest, agent.Path, package.UpdateWord, $"{Path.GetFileNameWithoutExtension(agent.Path)} {package.UpdateWord}");
        }

        var arguments = $"install -g {package.NpmName}@latest";
        return tools.Find(NpmFolder) is { } npm ? Create(latest, npm, arguments, $"npm {arguments}") : new(latest, string.Empty);
    }

    /// <summary>Asks the package manager of Windows.</summary>
    /// <param name="package">How the maker publishes the agent.</param>
    /// <param name="path">Where the agent is.</param>
    /// <param name="version">Its version.</param>
    /// <param name="tools">What to look with.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>What it offers, or null when it has not installed the agent.</returns>
    private static async Task<AgentUpdate?> AskWingetAsync(AgentPackage package, string path, string version, AgentUpdateTools tools, CancellationToken cancellationToken)
    {
        // The installers of the makers use this folder. The same version can be there and in winget.
        var own = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local");
        if (!OperatingSystem.IsWindows() || package.WingetId.Length == 0 || path.StartsWith(own, StringComparison.OrdinalIgnoreCase) || tools.Find("winget") is not { } winget)
        {
            return null;
        }

        var start = CreateStart(winget, ["list", "--id", package.WingetId, "--exact", "--source", "winget", "--disable-interactivity"]);
        var command = $"upgrade --id {package.WingetId} --exact";
        return Read(await tools.Ask(start, cancellationToken).ConfigureAwait(false), package.WingetId, version) is { } latest
            ? Create(latest, winget, $"{command} --source winget --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", $"winget {command}")
            : null;
    }

    /// <summary>Asks Homebrew.</summary>
    /// <param name="token">Its name for the agent.</param>
    /// <param name="isCask">Whether the maker has built the program.</param>
    /// <param name="version">The version of the agent.</param>
    /// <param name="tools">What to look with.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>What it offers.</returns>
    private static async Task<AgentUpdate> AskBrewAsync(string token, bool isCask, string version, AgentUpdateTools tools, CancellationToken cancellationToken)
    {
        if (tools.Find("brew") is not { } brew)
        {
            return AgentUpdate.None;
        }

        // Agents that can update themselves are only listed when they are asked for in this way.
        string[] question = isCask ? ["outdated", "--verbose", "--cask", "--greedy", token] : ["outdated", "--verbose", "--formula", token];
        var latest = Read(await tools.Ask(CreateStart(brew, question), cancellationToken).ConfigureAwait(false), token, version) ?? string.Empty;
        var arguments = $"upgrade {(isCask ? "--cask" : "--formula")} {token}";
        return Create(latest, brew, arguments, $"brew {arguments}");
    }

    /// <summary>Describes a newer version.</summary>
    /// <param name="version">The version.</param>
    /// <param name="program">The program that installs it.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="command">What a person would type.</param>
    /// <returns>The description.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static AgentUpdate Create(string version, string program, string arguments, string command) => new(version, command) { Program = program, Arguments = arguments };

    /// <summary>Finds the name that Homebrew has for a program.</summary>
    /// <param name="path">Where the program is.</param>
    /// <param name="folder">The folder of Homebrew.</param>
    /// <returns>The name, or null when the program is not in that folder.</returns>
    private static string? FindToken(string path, string folder)
    {
        var start = path.IndexOf(folder, StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        var rest = path[(start + folder.Length)..];
        var end = rest.IndexOf('/', StringComparison.Ordinal);
        return end > 0 ? rest[..end] : null;
    }

    /// <summary>Checks whether npm has installed an agent. On Windows its programs are in a folder of their own. On other systems they are links into its packages.</summary>
    /// <param name="package">How its maker publishes it.</param>
    /// <param name="path">Where it is.</param>
    /// <returns>Whether npm can update it.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsFromNpm(AgentPackage package, string path) => OperatingSystem.IsWindows()
        ? Path.GetFileName(Path.GetDirectoryName(path)) == NpmFolder
        : AgentLocator.Resolve(path).Contains($"/node_modules/{package.NpmName}/", StringComparison.Ordinal);

    /// <summary>Describes how to start a package manager.</summary>
    /// <param name="program">The program.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <returns>The description.</returns>
    private static ProcessStartInfo CreateStart(string program, string[] arguments) => new(program, arguments)
    {
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
    };
}
