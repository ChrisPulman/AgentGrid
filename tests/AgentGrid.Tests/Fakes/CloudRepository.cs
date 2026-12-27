// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Tests.Fakes;

/// <summary>A project whose server has an address like one on GitHub, and an agent there that pushes to it.</summary>
internal sealed class CloudRepository : IDisposable
{
    /// <summary>The name on the server.</summary>
    internal const string Name = "example/project";

    /// <summary>The file that the agent adds.</summary>
    internal const string NewFile = "health.txt";

    /// <summary>The command that copies a repository, and the folder with the copy of the agent.</summary>
    private const string CloneCommand = "clone";

    /// <summary>Keeps Git from writing more than the answer.</summary>
    private const string Quiet = "--quiet";

    /// <summary>The folder with the server and the clone of the agent.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>Initializes a new instance of the <see cref="CloudRepository"/> class.</summary>
    /// <param name="project">The project of the user.</param>
    private CloudRepository(TestRepository project) => Project = project;

    /// <summary>Gets the project of the user.</summary>
    public TestRepository Project { get; }

    /// <summary>Gets the address of the server.</summary>
    public string Address => $"{_folder.Path.Replace('\\', '/')}/github.com/{Name}.git";

    /// <summary>Gets the clone of the agent.</summary>
    private string Clone => Path.Combine(_folder.Path, CloneCommand);

    /// <inheritdoc/>
    public void Dispose()
    {
        Project.Dispose();
        _folder.Dispose();
    }

    /// <summary>Creates a project that is pushed.</summary>
    /// <returns>The project.</returns>
    internal static async Task<CloudRepository> CreateAsync()
    {
        var cloud = new CloudRepository(await TestRepository.CreateAsync());
        _ = await cloud.Project.GitAsync(CloneCommand, Quiet, "--bare", cloud.Project.Remote, cloud.Address);
        _ = await cloud.Project.GitAsync("remote", "set-url", "origin", cloud.Address);
        _ = await cloud.Project.GitAsync(CloneCommand, Quiet, cloud.Address, cloud.Clone);
        await TestRepository.IdentifyAsync(cloud.Clone);
        return cloud;
    }

    /// <summary>Works like the agent: changes a file and pushes that to a branch.</summary>
    /// <param name="branch">The branch.</param>
    /// <param name="content">The content of the new file.</param>
    /// <returns>A task that ends when it is pushed.</returns>
    internal async Task PushAsync(string branch, string content)
    {
        await File.WriteAllTextAsync(Path.Combine(Clone, NewFile), content);
        _ = await Git.ReadAsync(Clone, ["add", "."], CancellationToken.None);
        _ = await Git.ReadAsync(Clone, ["commit", Quiet, "--message", "Add the check"], CancellationToken.None);
        _ = await Git.ReadAsync(Clone, ["push", Quiet, "origin", $"HEAD:refs/heads/{branch}"], CancellationToken.None);
    }

    /// <summary>Creates a run in the folder of the user.</summary>
    /// <param name="session">The conversation, or an empty string.</param>
    /// <param name="permission">What the agent may do.</param>
    /// <returns>The run.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal RunRequest CreateRun(string session = "", PermissionLevel permission = PermissionLevel.AutoEdit) =>
        new(Guid.NewGuid(), "id", "Cloud", string.Empty, string.Empty, permission, Project.Root, "Be brief", "Add a check", session, Guid.Empty, 0);
}
