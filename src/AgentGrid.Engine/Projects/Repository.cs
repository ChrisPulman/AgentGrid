// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Reads the state of a repository.</summary>
internal static class Repository
{
    /// <summary>The most changed files to list.</summary>
    private const int MaxFiles = 2000;

    /// <summary>The most branches to list.</summary>
    private const int MaxBranches = 200;

    /// <summary>The fields before the path of a changed file.</summary>
    private const int ChangedFields = 8;

    /// <summary>The fields before the path of a file with a conflict.</summary>
    private const int ConflictFields = 10;

    /// <summary>The start of the full name of a local branch.</summary>
    private const string LocalPrefix = "refs/heads/";

    /// <summary>The start of the full name of a remote branch.</summary>
    private const string RemotePrefix = "refs/remotes/";

    /// <summary>The characters in the name of a commit.</summary>
    private static readonly SearchValues<char> _digits = SearchValues.Create("0123456789abcdef");

    /// <summary>Finds the top folder of a repository.</summary>
    /// <param name="folder">A folder inside it.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The top folder, or an empty string when the folder is not in a repository.</returns>
    internal static async Task<string> FindRootAsync(string folder, CancellationToken cancellationToken)
    {
        try
        {
            var result = await Git.RunAsync(folder, ["rev-parse", "--show-toplevel"], cancellationToken).ConfigureAwait(false);
            return result.IsSuccess ? Path.GetFullPath(result.Output.TrimEnd('\n')) : string.Empty;
        }
        catch (InvalidOperationException)
        {
            // Git is not installed, so the folder is just a folder.
            return string.Empty;
        }
    }

    /// <summary>Finds the place of a folder in its repository. Git compares the folders, because a path can lead through a link, as /tmp does on a Mac.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The path below the top folder with slashes, which every host understands. It is empty for the top folder.</returns>
    internal static async Task<string> FindInnerAsync(string folder, CancellationToken cancellationToken) =>
        (await Git.ReadAsync(folder, ["rev-parse", "--show-prefix"], cancellationToken).ConfigureAwait(false)).TrimEnd('\n').TrimEnd('/');

    /// <summary>Reads the state.</summary>
    /// <param name="root">The top folder.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The state.</returns>
    internal static async Task<RepositoryState> ReadAsync(string root, CancellationToken cancellationToken)
    {
        var status = Git.ReadAsync(root, ["--no-optional-locks", "status", "--porcelain=v2", "--branch", "-z", "--untracked-files=all", "--no-renames"], cancellationToken);
        var branches = Git.ReadAsync(root, ["for-each-ref", "--sort=-committerdate", "--format=%(refname)", "refs/heads", "refs/remotes"], cancellationToken);
        var remote = Git.RunAsync(root, ["remote", "get-url", "origin"], cancellationToken);
        var merging = Git.RunAsync(root, ["name-rev", "--name-only", "MERGE_HEAD"], cancellationToken);
        await Task.WhenAll(status, branches, remote, merging).ConfigureAwait(false);
        var state = Parse(await status.ConfigureAwait(false));
        var origin = await remote.ConfigureAwait(false);
        var other = await merging.ConfigureAwait(false);
        return state with
        {
            Root = root,
            Remote = origin.IsSuccess ? HideAccount(origin.Output.Trim()) : string.Empty,
            Merging = other.IsSuccess ? other.Output.Trim() : string.Empty,
            Branches = ListBranches(await branches.ConfigureAwait(false)),
        };
    }

    /// <summary>Finds the address that a repository is pushed to.</summary>
    /// <param name="root">The top folder.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The address without an account, or an empty string when there is none.</returns>
    internal static async Task<string> FindRemoteAsync(string root, CancellationToken cancellationToken)
    {
        var result = await Git.RunAsync(root, ["remote", "get-url", "origin"], cancellationToken).ConfigureAwait(false);
        var address = result.IsSuccess ? result.Output.Trim() : string.Empty;

        // The name in such an address can be a token. It is not needed for an address that starts with ssh, where it is part of the way.
        return Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme.StartsWith("http", StringComparison.Ordinal) && uri.UserInfo.Length > 0
            ? new UriBuilder(uri) { UserName = string.Empty, Password = string.Empty }.Uri.ToString()
            : address;
    }

    /// <summary>Finds out which commits a repository has.</summary>
    /// <param name="root">The top folder.</param>
    /// <param name="commits">The commits to look for.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The commits it has.</returns>
    internal static async Task<string[]> FilterCommitsAsync(string root, string[] commits, CancellationToken cancellationToken)
    {
        var known = new List<string>(commits.Length);
        foreach (var commit in commits)
        {
            if (IsCommit(commit) && (await Git.RunAsync(root, ["cat-file", "-e", $"{commit}^{{commit}}"], cancellationToken).ConfigureAwait(false)).IsSuccess)
            {
                known.Add(commit);
            }
        }

        return [.. known];
    }

    /// <summary>Checks whether a text is the name of a commit and nothing else.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Whether it is.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static bool IsCommit(string text) => text.Length > 0 && !text.AsSpan().ContainsAnyExcept(_digits);

    /// <summary>Parses the output of <c>git status</c>.</summary>
    /// <param name="status">The output.</param>
    /// <returns>The branch and the changed files.</returns>
    internal static RepositoryState Parse(ReadOnlySpan<char> status)
    {
        var branch = string.Empty;
        var head = string.Empty;
        var hasUpstream = false;
        var (ahead, behind) = (0, 0);
        var files = new List<ChangedFile>();
        foreach (var range in status.Split('\0'))
        {
            var line = status[range];
            if (line.StartsWith("# branch.head "))
            {
                branch = line["# branch.head ".Length..].ToString();
            }
            else if (line.StartsWith("# branch.oid "))
            {
                head = line["# branch.oid ".Length..].ToString();
            }
            else if (line.StartsWith("# branch.ab "))
            {
                hasUpstream = true;
                (ahead, behind) = ParseDistance(line["# branch.ab ".Length..]);
            }
            else if (files.Count < MaxFiles && ParseFile(line) is { } file)
            {
                files.Add(file);
            }
        }

        return new(branch, string.Empty, hasUpstream, ahead, behind, string.Empty, [.. files], []) { HeadCommit = head };
    }

    /// <summary>Removes a password from an address.</summary>
    /// <param name="address">The address.</param>
    /// <returns>The address that can be shown.</returns>
    internal static string HideAccount(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.UserInfo.Contains(':')
            ? new UriBuilder(uri) { UserName = string.Empty, Password = string.Empty }.Uri.ToString()
            : address;

    /// <summary>Parses how far a branch is from its remote.</summary>
    /// <param name="text">Text such as <c>+1 -2</c>.</param>
    /// <returns>The commits on each side.</returns>
    private static (int Ahead, int Behind) ParseDistance(ReadOnlySpan<char> text)
    {
        var space = text.IndexOf(' ');
        _ = int.TryParse(text[..space], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var ahead);
        _ = int.TryParse(text[(space + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var behind);
        return (ahead, -behind);
    }

    /// <summary>Parses a changed file.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The file, or <see langword="null"/> when the line is about something else.</returns>
    private static ChangedFile? ParseFile(ReadOnlySpan<char> line) => line switch
    {
        ['?', ' ', .. var path] => new(path.ToString(), ChangeKind.Added),
        ['1', ' ', var staged, var changed, ..] => new(SkipFields(line, ChangedFields), Classify(staged, changed)),
        ['u', ' ', ..] => new(SkipFields(line, ConflictFields), ChangeKind.Conflict),
        _ => null,
    };

    /// <summary>Finds out how a file changed.</summary>
    /// <param name="staged">The change that is prepared for a commit.</param>
    /// <param name="changed">The change in the folder.</param>
    /// <returns>The change against the last commit.</returns>
    private static ChangeKind Classify(char staged, char changed) => (staged, changed) switch
    {
        (_, 'D') or ('D', '.') => ChangeKind.Deleted,
        ('A', _) => ChangeKind.Added,
        _ => ChangeKind.Modified,
    };

    /// <summary>Finds the path at the end of a line.</summary>
    /// <param name="line">The line.</param>
    /// <param name="count">The number of fields before it.</param>
    /// <returns>The path, which may contain spaces.</returns>
    private static string SkipFields(ReadOnlySpan<char> line, int count)
    {
        for (var index = 0; index < count; index++)
        {
            line = line[(line.IndexOf(' ') + 1)..];
        }

        return line.ToString();
    }

    /// <summary>Lists the branches. A remote branch is left out when there is a local one with its name.</summary>
    /// <param name="names">The full names, one on each line.</param>
    /// <returns>The short names, local ones first.</returns>
    private static string[] ListBranches(string names)
    {
        var local = new List<string>();
        var remote = new List<string>();
        foreach (var range in names.AsSpan().Split('\n'))
        {
            var name = names.AsSpan(range);
            if (name.StartsWith(LocalPrefix))
            {
                local.Add(name[LocalPrefix.Length..].ToString());
            }
            else if (name.StartsWith(RemotePrefix) && !name.EndsWith("/HEAD"))
            {
                remote.Add(name[RemotePrefix.Length..].ToString());
            }
        }

        _ = remote.RemoveAll(name => local.Contains(name[(name.IndexOf('/', StringComparison.Ordinal) + 1)..]));
        local.AddRange(remote);
        return local.Count > MaxBranches ? [.. local[..MaxBranches]] : [.. local];
    }
}
