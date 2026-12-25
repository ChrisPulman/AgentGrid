// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Updates;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Engine.Drivers;

/// <summary>Finds newer versions of installed agents. It asks the package manager that installed them and changes nothing.</summary>
internal static class AgentUpdates
{
    /// <summary>The folder that npm keeps programs in.</summary>
    private const string NpmFolder = "npm";

    /// <summary>How long a package manager may take.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    /// <summary>Looks for a newer version. An agent that updates itself is left out.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="version">Its version.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The newer version.</returns>
    internal static async Task<AgentUpdate> FindAsync(AgentSpec agent, string version, CancellationToken cancellationToken)
    {
        if (AgentPackages.Find(agent.Kind) is not { } package || version.Length == 0 || CreateQuestion(package, agent.Path, AgentLocator.FindProgram) is not { } question)
        {
            return AgentUpdate.None;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Patience);
        try
        {
            var answer = await ToolProcess.RunAsync(question.Start, limit.Token).ConfigureAwait(false);
            var latest = Read(answer.Output, question.Marker, version);
            return latest.Length > 0 ? new(latest, question.Command) : AgentUpdate.None;
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or InvalidOperationException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // Without a network, nobody knows. The next search asks again.
            Debug.WriteLine(exception.Message);
            return AgentUpdate.None;
        }
    }

    /// <summary>Reads the newest version from the words of a package manager.</summary>
    /// <param name="text">What it wrote.</param>
    /// <param name="marker">What stands in the line about the agent before its versions, or an empty string when there is only one line.</param>
    /// <param name="version">The version of the agent.</param>
    /// <returns>The newer version, or an empty string.</returns>
    internal static string Read(string text, string marker, string version)
    {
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
            var last = marker.Length == 0 ? first : AgentVersion.Parse(rest[(rest.IndexOf(first, StringComparison.Ordinal) + first.Length)..]);
            if ((marker.Length == 0 || first == version) && ReleaseVersion.IsNewer(last, version))
            {
                return last;
            }
        }

        return string.Empty;
    }

    /// <summary>Chooses whom to ask about an agent.</summary>
    /// <param name="package">How its maker publishes it.</param>
    /// <param name="path">Where it is.</param>
    /// <param name="find">Finds a program on this machine.</param>
    /// <returns>The question, what stands before the versions in the answer, and the command for the update, or null when nobody can be asked.</returns>
    internal static (ProcessStartInfo Start, string Marker, string Command)? CreateQuestion(AgentPackage package, string path, Func<string, string?> find)
    {
        if (package.NpmName.Length > 0 && IsFromNpm(package, path))
        {
            return find(NpmFolder) is { } npm
                ? (CreateStart(npm, ["view", package.NpmName, "version"]), string.Empty, $"npm install -g {package.NpmName}@latest")
                : null;
        }

        return OperatingSystem.IsWindows() && package.WingetId.Length > 0 && find("winget") is { } winget
            ? (CreateStart(winget, ["list", "--id", package.WingetId, "--exact", "--source", "winget", "--disable-interactivity"]), package.WingetId, $"winget upgrade --id {package.WingetId} --exact")
            : null;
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
