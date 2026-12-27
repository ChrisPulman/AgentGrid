// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks host-side prompt references against real Git ignore rules and local file boundaries.</summary>
internal sealed class ProjectReferenceTests
{
    /// <summary>A file ignored after it was committed.</summary>
    private const string Secret = "secret.txt";

    /// <summary>An ordinary working file.</summary>
    private const string Source = "source.cs";

    /// <summary>The current uncommitted text.</summary>
    private const string Current = "first\nsecond\nthird\n";

    /// <summary>The byte limit of a reference preview.</summary>
    private const int MaxBytes = 256 * 1024;

    /// <summary>Search respects ignored tracked files as well as ignored untracked files.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SearchExcludesAllIgnoredPaths()
    {
        using var repository = await TestRepository.CreateAsync();
        repository.Write(Secret, "private");
        _ = await repository.CommitAsync("tracked secret", Secret);
        repository.Write(".gitignore", $"{Secret}\nignored.txt\n");
        repository.Write("ignored.txt", "private");
        repository.Write(Source, Current);
        var answer = await repository.Service.RunAsync(new(ProjectAction.SearchReferences, repository.Root), PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(answer.Problem).IsEmpty();
        var paths = Array.ConvertAll(answer.Entries, static entry => entry.Path);
        await Assert.That(paths).Contains(Source);
        await Assert.That(paths).Contains(TestRepository.FileName);
        await Assert.That(paths).DoesNotContain(Secret);
        await Assert.That(paths).DoesNotContain("ignored.txt");
        var selected = await repository.Service.RunAsync(new(ProjectAction.SearchReferences, repository.Root) { Text = "SOURCE" }, PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(selected.Entries).HasSingleItem();
        await Assert.That(selected.Entries[0].Path).IsEqualTo(Source);
    }

    /// <summary>The preview reads working changes and a subsequent read sees stale selections.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReadsCurrentTextAndRejectsNewIgnoreRule()
    {
        using var repository = await TestRepository.CreateAsync();
        repository.Write(Source, Current);
        var command = new ProjectCommand(ProjectAction.ReadReference, repository.Root) { Name = Source };
        var first = await repository.Service.RunAsync(command, PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(first.Problem).IsEmpty();
        await Assert.That(first.Text).IsEqualTo(Current);
        repository.Write(Source, "changed");
        var next = await repository.Service.RunAsync(command, PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(next.Text).IsEqualTo("changed");
        repository.Write(".gitignore", Source);
        var ignored = await repository.Service.RunAsync(command, PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(ignored.Problem).Contains("ignored");
        await Assert.That(ignored.Text).IsEmpty();
    }

    /// <summary>Direct requests cannot bypass path restrictions.</summary>
    /// <param name="path">The forbidden path.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("../outside.txt")]
    [Arguments(".git/config")]
    [Arguments(".GIT/config")]
    [Arguments("folder/../source.cs")]
    [Arguments("source.cs:stream")]
    internal async Task RejectsUnsafePaths(string path)
    {
        using var repository = await TestRepository.CreateAsync();
        var answer = await repository.Service.RunAsync(new(ProjectAction.ReadReference, repository.Root) { Name = path }, PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(answer.Problem).IsNotEmpty();
        await Assert.That(answer.Text).IsEmpty();
    }

    /// <summary>Files outside a repository cannot be read through an absolute name.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsAbsolutePaths()
    {
        using var repository = await TestRepository.CreateAsync();
        var command = new ProjectCommand(ProjectAction.ReadReference, repository.Root) { Name = Path.Combine(repository.Root, TestRepository.FileName) };
        var answer = await repository.Service.RunAsync(command, PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(answer.Problem).IsNotEmpty();
        await Assert.That(answer.Text).IsEmpty();
    }

    /// <summary>Malformed and binary content and oversized text are rejected before entering a prompt.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsBinaryInvalidAndOversizedFiles()
    {
        using var repository = await TestRepository.CreateAsync();
        var path = Path.Combine(repository.Root, Source);
        var command = new ProjectCommand(ProjectAction.ReadReference, repository.Root) { Name = Source };
        await File.WriteAllBytesAsync(path, "binary\0data"u8.ToArray());
        var binary = await repository.Service.RunAsync(command, PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(binary.Problem).Contains("Binary");
        await Assert.That(binary.Text).IsEmpty();
        await File.WriteAllBytesAsync(path, [byte.MaxValue]);
        var invalid = await repository.Service.RunAsync(command, PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(invalid.Problem).IsNotEmpty();
        await Assert.That(invalid.Text).IsEmpty();
        repository.Write(Source, new('a', MaxBytes + 1));
        var oversized = await repository.Service.RunAsync(command, PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(oversized.Problem).Contains("256 KiB");
        await Assert.That(oversized.Text).IsEmpty();
    }

    /// <summary>A symbolic link cannot expose a file outside the project, through either search or direct read.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsLinkedFiles()
    {
        Skip.When(OperatingSystem.IsWindows(), "Links need the rights of an administrator on Windows.");
        using var repository = await TestRepository.CreateAsync();
        _ = File.CreateSymbolicLink(Path.Combine(repository.Root, Source), Path.Combine(repository.Root, TestRepository.FileName));
        var read = await repository.Service.RunAsync(new(ProjectAction.ReadReference, repository.Root) { Name = Source }, PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(read.Problem).Contains("Linked");
        await Assert.That(read.Text).IsEmpty();
        var search = await repository.Service.RunAsync(new(ProjectAction.SearchReferences, repository.Root) { Text = Source }, PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(search.Entries).IsEmpty();
    }
}
