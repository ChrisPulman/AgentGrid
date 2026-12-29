// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace AgentGrid.Engine.Projects;

/// <summary>Runs Git and the GitHub command line with the accounts that are set up on this host.</summary>
internal static class Git
{
    /// <summary>The variable that names the file with the list of what will be committed.</summary>
    private const string IndexVariable = "GIT_INDEX_FILE";

    /// <summary>The problem of a host without Git.</summary>
    private const string GitMissing = "Git is not installed on this host. Install it from https://git-scm.com.";

    /// <summary>The problem of a host without the GitHub command line.</summary>
    private const string GitHubMissing = "Pull requests need the GitHub command line on this host. Install it from https://cli.github.com and run: gh auth login";

    /// <summary>The options of every command. Git tidies up before it ends, because nobody waits for a program it leaves behind.</summary>
    private static readonly string[] _options =
        ["-c", "core.quotepath=false", "-c", "protocol.ext.allow=never", "-c", "gc.autoDetach=false", "-c", "maintenance.autoDetach=false"];

    /// <summary>The variables that keep the programs from waiting for a person, and the language of their messages.</summary>
    private static readonly (string Name, string Value)[] _settings =
    [
        ("GIT_EDITOR", "true"),
        ("GIT_LFS_SKIP_SMUDGE", "1"),
        ("NO_COLOR", "1"),
        ("LC_ALL", "C"),
    ];

    /// <summary>The variables that would send a command to another repository.</summary>
    private static readonly string[] _unwanted = ["GIT_DIR", "GIT_WORK_TREE", "GIT_COMMON_DIR", IndexVariable];

    /// <summary>The identity of the commits that AgentGrid makes to move work between hosts. They never enter a branch.</summary>
    private static readonly (string Name, string Value)[] _identity =
    [
        ("GIT_AUTHOR_NAME", "AgentGrid"),
        ("GIT_AUTHOR_EMAIL", "agentgrid@localhost"),
        ("GIT_COMMITTER_NAME", "AgentGrid"),
        ("GIT_COMMITTER_EMAIL", "agentgrid@localhost"),
    ];

    /// <summary>Runs a Git command.</summary>
    /// <param name="folder">Where to run it.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    /// <returns>How it ended.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<GitResult> RunAsync(string folder, string[] arguments, CancellationToken cancellationToken) =>
        StartAsync("git", [.. _options, .. arguments], folder, string.Empty, cancellationToken);

    /// <summary>Runs an operation that can publish history under the verified user account.</summary>
    /// <param name="root">The project checkout.</param>
    /// <param name="arguments">Git arguments.</param>
    /// <param name="token">Command lifetime.</param>
    /// <returns>The Git result.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<GitResult> PublishAsync(string root, string[] arguments, CancellationToken token) =>
        StartAsync("git", [.. _options, .. arguments], root, string.Empty, token, publish: true);

    /// <summary>Runs a Git command that must succeed.</summary>
    /// <param name="folder">Where to run it.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    /// <returns>What it wrote, without the last line break.</returns>
    internal static async Task<string> ReadAsync(string folder, string[] arguments, CancellationToken cancellationToken) =>
        (await RunAsync(folder, arguments, cancellationToken).ConfigureAwait(false)).Require().TrimEnd('\n');

    /// <summary>Runs a Git command that builds a commit without touching what the user prepared.</summary>
    /// <param name="folder">Where to run it.</param>
    /// <param name="index">The file to use in place of the user's list of what will be committed.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    /// <returns>What it wrote, without the last line break.</returns>
    internal static async Task<string> BuildAsync(string folder, string index, string[] arguments, CancellationToken cancellationToken) =>
        (await StartAsync("git", arguments, folder, index, cancellationToken).ConfigureAwait(false)).Require().TrimEnd('\n');

    /// <summary>Runs a comparison with a private index and private writable object store.</summary>
    /// <param name="root">Repository root.</param>
    /// <param name="scratch">Private comparison directory.</param>
    /// <param name="arguments">Git arguments.</param>
    /// <param name="token">Cancels the command.</param>
    /// <returns>The result without its final line break.</returns>
    internal static async Task<string> CompareAsync(string root, DirectoryInfo scratch, string[] arguments, CancellationToken token)
    {
        var index = Path.Combine(scratch.FullName, "index");
        var objects = Path.Combine(scratch.FullName, "objects");
        var result = await StartAsync("git", [.. _options, .. arguments], root, index, token, objects).ConfigureAwait(false);
        return result.Require().TrimEnd('\n');
    }

    /// <summary>Runs the GitHub command line.</summary>
    /// <param name="folder">Where to run it.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    /// <returns>What it wrote.</returns>
    internal static async Task<string> RunGitHubAsync(string folder, string[] arguments, CancellationToken cancellationToken) =>
        (await StartAsync("gh", arguments, folder, string.Empty, cancellationToken).ConfigureAwait(false)).Require();

    /// <summary>Starts a program and waits for it.</summary>
    /// <param name="program">The program.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="folder">Where to run it.</param>
    /// <param name="index">The list of what will be committed, or an empty string for the user's own.</param>
    /// <param name="cancellationToken">Stops the program.</param>
    /// <param name="objects">Optional private object directory for a comparison.</param>
    /// <param name="publish">Whether the operation may publish user commits.</param>
    /// <returns>How it ended.</returns>
    /// <exception cref="InvalidOperationException">The program is not installed.</exception>
    private static async Task<GitResult> StartAsync(string program, string[] arguments, string folder, string index, CancellationToken cancellationToken, string? objects = null, bool publish = false)
    {
        var start = new ProcessStartInfo(program, arguments)
        {
            WorkingDirectory = folder,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        GitInteraction.Configure(start);
        foreach (var name in _unwanted)
        {
            _ = start.Environment.Remove(name);
        }

        foreach (var (name, value) in _settings)
        {
            start.Environment[name] = value;
        }

        if (publish)
        {
            await GitPublication.ConfigureAsync(start, folder, cancellationToken).ConfigureAwait(false);
        }

        if (objects is not null)
        {
            start.Environment["GIT_OBJECT_DIRECTORY"] = objects;
        }

        if (index.Length > 0)
        {
            start.Environment[IndexVariable] = index;
            foreach (var (name, value) in _identity)
            {
                start.Environment[name] = value;
            }
        }

        try
        {
            return await ToolProcess.RunAsync(start, cancellationToken).ConfigureAwait(false);
        }
        catch (Win32Exception exception)
        {
            const int fileNotFound = 2;
            var missing = program == "git" ? GitMissing : GitHubMissing;
            var message = exception.NativeErrorCode == fileNotFound && Directory.Exists(folder)
                ? missing
                : $"Could not start {program} (system error {exception.NativeErrorCode}). Check the working folder, permissions and available resources.";
            throw new InvalidOperationException(message, exception);
        }
    }
}
