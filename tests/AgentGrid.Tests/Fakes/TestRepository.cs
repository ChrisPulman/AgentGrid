// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Tests.Fakes;

/// <summary>A real repository in a temporary folder.</summary>
internal sealed class TestRepository : IDisposable
{
    /// <summary>The file of the first commit.</summary>
    public const string FileName = "read me.txt";

    /// <summary>The folder with everything.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>Gets the service to test.</summary>
    public ProjectService Service { get; } = new(Path.GetTempPath);

    /// <summary>Gets the folder of the repository.</summary>
    public string Root => Path.Combine(_folder.Path, "project");

    /// <summary>Gets the folder of the repository that this one pushes to.</summary>
    public string Remote => Path.Combine(_folder.Path, "remote.git");

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => _folder.Dispose();

    /// <summary>Creates a repository with one commit that has been pushed.</summary>
    /// <returns>The repository.</returns>
    internal static async Task<TestRepository> CreateAsync()
    {
        var repository = new TestRepository();
        _ = await repository.RunAsync(ProjectAction.Create).ConfigureAwait(false);
        await IdentifyAsync(repository.Root).ConfigureAwait(false);
        await repository.GitAsync("init", "--bare", "--quiet", "--initial-branch=main", repository.Remote).ConfigureAwait(false);
        await repository.GitAsync("remote", "add", "origin", repository.Remote).ConfigureAwait(false);
        repository.Write(FileName, "one\ntwo\nthree\n");
        _ = await repository.CommitAsync("First", FileName).ConfigureAwait(false);
        _ = await repository.RunAsync(ProjectAction.Push).ConfigureAwait(false);
        return repository;
    }

    /// <summary>Gives a repository an author, because a build server has none.</summary>
    /// <param name="root">The repository.</param>
    /// <returns>A task that ends when it is set.</returns>
    internal static async Task IdentifyAsync(string root)
    {
        (string Name, string Value)[] settings = [("user.name", "Tester"), ("user.email", "tester@localhost"), ("core.autocrlf", "false")];
        foreach (var (name, value) in settings)
        {
            _ = await Git.ReadAsync(root, ["config", name, value], CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Writes a file.</summary>
    /// <param name="name">The name.</param>
    /// <param name="content">The content.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Write(string name, string content) => File.WriteAllText(Path.Combine(Root, name), content);

    /// <summary>Reads a file.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The content.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal string Read(string name) => File.ReadAllText(Path.Combine(Root, name));

    /// <summary>Runs Git directly.</summary>
    /// <param name="arguments">The arguments.</param>
    /// <returns>What it wrote.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task<string> GitAsync(params string[] arguments) => Git.ReadAsync(Root, arguments, CancellationToken.None);

    /// <summary>Carries out a command.</summary>
    /// <param name="action">The action.</param>
    /// <param name="name">The name it needs.</param>
    /// <param name="paths">The files it needs.</param>
    /// <returns>The answer.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task<ProjectAnswer> RunAsync(ProjectAction action, string name = "", params string[] paths) =>
        Service.RunAsync(new(action, Root) { Name = name, Paths = paths }, PermissionLevel.AutoEdit, CancellationToken.None);

    /// <summary>Commits files.</summary>
    /// <param name="message">The message.</param>
    /// <param name="paths">The files.</param>
    /// <returns>The answer.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task<ProjectAnswer> CommitAsync(string message, params string[] paths) =>
        Service.RunAsync(new(ProjectAction.Commit, Root) { Text = message, Paths = paths }, PermissionLevel.AutoEdit, CancellationToken.None);

    /// <summary>Changes a file on two branches so that they cannot be merged, and starts the merge.</summary>
    /// <returns>The answer to the merge.</returns>
    internal async Task<ProjectAnswer> CreateConflictAsync()
    {
        const string Branch = "other";
        _ = await RunAsync(ProjectAction.CreateBranch, Branch).ConfigureAwait(false);
        Write(FileName, "one\ntheirs\nthree\n");
        _ = await CommitAsync("Theirs", FileName).ConfigureAwait(false);
        _ = await RunAsync(ProjectAction.Switch, "main").ConfigureAwait(false);
        Write(FileName, "one\nours\nthree\n");
        _ = await CommitAsync("Ours", FileName).ConfigureAwait(false);
        return await RunAsync(ProjectAction.Merge, Branch).ConfigureAwait(false);
    }
}
