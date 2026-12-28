// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests the repositories and copies that a host keeps for the grid.</summary>
internal sealed class WorkspaceTests
{
    /// <summary>The name of a file in a copy.</summary>
    private const string FileName = "file.txt";

    /// <summary>Waits for a Windows sharing violation to clear and removes the entire checkout.</summary>
    /// <returns>The deletion checks.</returns>
    [Test]
    internal async Task RemovesCheckoutAfterHandleRelease()
    {
        using var folder = new TestFolder();
        var checkout = Directory.CreateDirectory(Path.Combine(folder.Path, "checkout"));
        var marker = Path.Combine(checkout.FullName, "marker");
        await File.WriteAllTextAsync(marker, "ready");
        Task deletion;
        await using (var locked = File.Open(Path.Combine(checkout.FullName, FileName), FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite))
        {
            deletion = Task.Run(() => Workspaces.DeleteFolder(checkout));
            await Wait.UntilAsync(() => !File.Exists(marker) || deletion.IsCompleted);
            if (OperatingSystem.IsWindows())
            {
                await Assert.That(deletion.IsCompleted).IsFalse();
            }
        }

        await deletion;
        await Assert.That(Directory.Exists(checkout.FullName)).IsFalse();
    }

    /// <summary>A host that is asked for the states of a project while it creates the repository waits, and then knows the state.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ListWaitsForANewRepository()
    {
        using var folder = new TestFolder();
        await using var workspaces = Create(folder, out var projects);
        var message = await PrepareAsync(folder);
        await Assert.That((await workspaces.ListAsync(message, CancellationToken.None)).Known).IsEmpty();
        var import = workspaces.ImportAsync(message, CancellationToken.None);
        await Wait.UntilAsync(() => Directory.Exists(Path.Combine(projects, $"{message.ProjectId:N}.git")) || import.IsCompleted);
        var known = (await workspaces.ListAsync(message, CancellationToken.None)).Known;
        await Assert.That(import.IsCompleted).IsTrue();
        await import;
        await Assert.That(known).Contains(message.Commit);
    }

    /// <summary>A repository that was not finished because the host stopped is finished later.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnfinishedRepositoryIsFinished()
    {
        using var folder = new TestFolder();
        await using var workspaces = Create(folder, out var projects);
        var message = await PrepareAsync(folder);
        var path = Path.Combine(projects, $"{message.ProjectId:N}.git");
        _ = Directory.CreateDirectory(Path.Combine(path, "objects"));
        await Assert.That((await workspaces.ListAsync(message, CancellationToken.None)).Known).IsEmpty();
        _ = await workspaces.ImportAsync(message, CancellationToken.None);
        await Assert.That((await workspaces.ListAsync(message, CancellationToken.None)).Known).Contains(message.Commit);

        // The next state only adds to the repository.
        var settings = await File.ReadAllTextAsync(Path.Combine(path, "config"));
        _ = await workspaces.ImportAsync(message, CancellationToken.None);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(path, "config"))).IsEqualTo(settings);
    }

    /// <summary>An old copy that a program still uses does not keep the other old copies on the disk.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UsedCopyDoesNotStopTheCleanUp()
    {
        using var folder = new TestFolder();
        await using var workspaces = Create(folder, out var projects);
        _ = Directory.CreateDirectory(projects);
        var copies = Array.ConvertAll(["a", "b", "c"], name => Path.Combine(folder.Path, "work", name));
        var startedAt = TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(1);
        foreach (var copy in copies)
        {
            _ = Directory.CreateDirectory(copy);
            await File.WriteAllTextAsync(Path.Combine(copy, FileName), copy);
        }

        await using (new FileStream(Path.Combine(copies[0], FileName), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await workspaces.CleanUpAsync(startedAt, CancellationToken.None);
        }

        // Only Windows keeps a file that is in use.
        await Assert.That(Directory.Exists(copies[0])).IsEqualTo(OperatingSystem.IsWindows());
        await Assert.That(Directory.Exists(copies[1])).IsFalse();
        await Assert.That(Directory.Exists(copies[^1])).IsFalse();
        await workspaces.CleanUpAsync(startedAt, CancellationToken.None);
        await Assert.That(Directory.Exists(copies[0])).IsFalse();
    }

    /// <summary>Deleting a copy leaves the files behind its links alone.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task FilesBehindLinksStayAsTheyAre()
    {
        // Windows only lets administrators create links.
        Skip.When(OperatingSystem.IsWindows(), "Links need the rights of an administrator on Windows.");
        using var folder = new TestFolder();
        var (own, copy) = (Path.Combine(folder.Path, "own"), Path.Combine(folder.Path, "copy"));
        _ = Directory.CreateDirectory(own);
        _ = Directory.CreateDirectory(copy);
        var file = Path.Combine(own, FileName);
        await File.WriteAllTextAsync(file, "mine");
        File.SetAttributes(file, FileAttributes.ReadOnly);
        _ = Directory.CreateSymbolicLink(Path.Combine(copy, "link"), own);
        Workspaces.DeleteFolder(new(copy));
        await Assert.That(Directory.Exists(copy)).IsFalse();
        await Assert.That((File.GetAttributes(file) & FileAttributes.ReadOnly) != 0).IsTrue();
    }

    /// <summary>Creates the repositories and copies of a host.</summary>
    /// <param name="folder">The folder of the host.</param>
    /// <param name="projects">Where the repositories are.</param>
    /// <returns>The repositories and copies.</returns>
    private static Workspaces Create(TestFolder folder, out string projects)
    {
        projects = Path.Combine(folder.Path, "projects");
        return new(projects, Path.Combine(folder.Path, "work"), new(Path.Combine(folder.Path, "files"), TimeProvider.System));
    }

    /// <summary>Creates a small project of the user and takes its state, which the host then takes over.</summary>
    /// <param name="folder">The folder of the host.</param>
    /// <returns>The state.</returns>
    private static async Task<WorkspaceMessage> PrepareAsync(TestFolder folder)
    {
        var root = Path.Combine(folder.Path, "project");
        _ = await Git.ReadAsync(folder.Path, ["init", "--quiet", root], CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(root, FileName), root);
        var message = new WorkspaceMessage(Guid.NewGuid(), Guid.NewGuid()) { Folder = root };
        return message with { Commit = await Snapshot.TakeAsync(root, $"{message.Id:N}", string.Empty, CancellationToken.None) };
    }
}
