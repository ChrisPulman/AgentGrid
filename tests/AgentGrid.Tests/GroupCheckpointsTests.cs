// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises durable group checkpoints against real repositories.</summary>
internal sealed class GroupCheckpointsTests
{
    /// <summary>The existing.txt fixture value.</summary>
    private const string ExistingPath = "existing.txt";

    /// <summary>The new.txt fixture value.</summary>
    private const string NewPath = "new.txt";

    /// <summary>The switch fixture value.</summary>
    private const string SwitchBranch = "switch";

    /// <summary>Inspection does not create checkpoint storage or lock files.</summary>
    /// <returns>The filesystem assertions.</returns>
    [Test]
    internal async Task InspectionDoesNotCreateStorage()
    {
        using var repo = await TestRepository.CreateAsync();
        var group = Guid.NewGuid();
        var host = Guid.NewGuid();
        var git = await repo.GitAsync("rev-parse", "--absolute-git-dir");
        var folder = Path.Combine(git, "agentgrid-turns");
        await Assert.That(await GroupCheckpoints.LatestAsync(repo.Root, group, host, CancellationToken.None)).IsNull();
        await Assert.That(Directory.Exists(folder)).IsFalse();
        _ = Directory.CreateDirectory(folder);
        await Assert.That(await GroupCheckpoints.LatestAsync(repo.Root, group, host, CancellationToken.None)).IsNull();
        await Assert.That(Directory.GetFileSystemEntries(folder).Length).IsEqualTo(0);
    }

    /// <summary>Dirty baselines and all changed paths survive preview and restore.</summary>
    /// <param name="dirty">Whether the original checkout contains local edits.</param>
    /// <returns>The restore assertions.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task RestoresExactBaseline(bool dirty)
    {
        using var repo = await TestRepository.CreateAsync();
        var group = Guid.NewGuid();
        var host = Guid.NewGuid();
        if (dirty)
        {
            repo.Write(TestRepository.FileName, "original local edits");
            repo.Write(ExistingPath, "untracked baseline");
        }

        var original = repo.Read(TestRepository.FileName);
        await Assert.That(await GroupCheckpoints.LatestAsync(repo.Root, group, host, CancellationToken.None)).IsNull();
        await GroupCheckpoints.BeginAsync(repo.Root, group, host, CancellationToken.None);
        repo.Write(TestRepository.FileName, "group changes");
        repo.Write("created.txt", "created by group");
        if (dirty)
        {
            File.Delete(Path.Combine(repo.Root, ExistingPath));
        }

        await GroupCheckpoints.SealAsync(repo.Root, group, host, CancellationToken.None);
        var checkpoint = (await GroupCheckpoints.LatestAsync(repo.Root, group, host, CancellationToken.None))!;
        await Assert.That(checkpoint.IsComplete).IsTrue();
        await Assert.That(checkpoint.History).IsEmpty();
        repo.Write("later.txt", "unrelated later work");
        await GroupCheckpoints.RestoreAsync(repo.Root, group, host, checkpoint.Id, false, CancellationToken.None);
        await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo("group changes");
        await GroupCheckpoints.RestoreAsync(repo.Root, group, host, checkpoint.Id, true, CancellationToken.None);
        await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo(original);
        await Assert.That(File.Exists(Path.Combine(repo.Root, "created.txt"))).IsFalse();
        await Assert.That(repo.Read("later.txt")).IsEqualTo("unrelated later work");
        if (dirty)
        {
            await Assert.That(repo.Read(ExistingPath)).IsEqualTo("untracked baseline");
        }
    }

    /// <summary>Pending checkpoints cannot be replaced or sealed by another identity.</summary>
    /// <returns>The owner and retry assertions.</returns>
    [Test]
    internal async Task RetainsPendingCheckpointAndOwner()
    {
        using var repo = await TestRepository.CreateAsync();
        var group = Guid.NewGuid();
        var host = Guid.NewGuid();
        await GroupCheckpoints.BeginAsync(repo.Root, group, host, CancellationToken.None);
        var checkpoint = (await GroupCheckpoints.LatestAsync(repo.Root, group, host, CancellationToken.None))!;
        await Assert.That(() => GroupCheckpoints.BeginAsync(repo.Root, group, host, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => GroupCheckpoints.BeginAsync(repo.Root, group, Guid.NewGuid(), CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => GroupCheckpoints.SealAsync(repo.Root, group, Guid.NewGuid(), CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => GroupCheckpoints.RestoreAsync(repo.Root, group, host, checkpoint.Id, true, CancellationToken.None)).Throws<InvalidOperationException>();
        repo.Write(TestRepository.FileName, "finished");
        await GroupCheckpoints.SealAsync(repo.Root, group, host, CancellationToken.None);
        await Assert.That((await GroupCheckpoints.LatestAsync(repo.Root, group, host, CancellationToken.None))!.Id).IsEqualTo(checkpoint.Id);
        await Assert.That(() => GroupCheckpoints.SealAsync(repo.Root, group, host, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Validation checks all files before writes and can be retried after correcting drift.</summary>
    /// <returns>The stale and retry assertions.</returns>
    [Test]
    internal async Task PreservesLaterEditsAndRejectsOlderCheckpoint()
    {
        using var repo = await TestRepository.CreateAsync();
        var group = Guid.NewGuid();
        var host = Guid.NewGuid();
        await GroupCheckpoints.BeginAsync(repo.Root, group, host, CancellationToken.None);
        repo.Write(TestRepository.FileName, "sealed");
        repo.Write(NewPath, "sealed new");
        await GroupCheckpoints.SealAsync(repo.Root, group, host, CancellationToken.None);
        var checkpoint = (await GroupCheckpoints.LatestAsync(repo.Root, group, host, CancellationToken.None))!;
        repo.Write(NewPath, "later edits");
        await Assert.That(() => GroupCheckpoints.RestoreAsync(repo.Root, group, host, checkpoint.Id, true, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo("sealed");
        await Assert.That(repo.Read(NewPath)).IsEqualTo("later edits");
        repo.Write(NewPath, "sealed new");
        await GroupCheckpoints.RestoreAsync(repo.Root, group, host, checkpoint.Id, false, CancellationToken.None);
        await GroupCheckpoints.BeginAsync(repo.Root, group, host, CancellationToken.None);
        await Assert.That(() => GroupCheckpoints.RestoreAsync(repo.Root, group, host, checkpoint.Id, true, CancellationToken.None)).Throws<InvalidOperationException>();
        await GroupCheckpoints.SealAsync(repo.Root, group, host, CancellationToken.None);
        await Assert.That(() => GroupCheckpoints.RestoreAsync(repo.Root, group, host, checkpoint.Id, false, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Branch and commit changes refuse sealing and restoring until the original identity returns.</summary>
    /// <param name="commit">Whether to advance HEAD instead of changing branches.</param>
    /// <returns>The identity assertions.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task RefusesRepositoryIdentityDrift(bool commit)
    {
        using var repo = await TestRepository.CreateAsync();
        var group = Guid.NewGuid();
        var host = Guid.NewGuid();
        var head = await repo.GitAsync("rev-parse", "HEAD");
        var branch = await repo.GitAsync("symbolic-ref", "--short", "HEAD");
        await GroupCheckpoints.BeginAsync(repo.Root, group, host, CancellationToken.None);
        if (commit)
        {
            _ = await repo.GitAsync("commit", "--allow-empty", "-m", "Advance identity");
        }
        else
        {
            _ = await repo.GitAsync(SwitchBranch, "-c", "other");
        }

        await Assert.That(() => GroupCheckpoints.SealAsync(repo.Root, group, host, CancellationToken.None)).Throws<InvalidOperationException>();
        _ = await repo.GitAsync("checkout", "-B", branch, head);
        repo.Write(TestRepository.FileName, "completed");
        await GroupCheckpoints.SealAsync(repo.Root, group, host, CancellationToken.None);
        var checkpoint = (await GroupCheckpoints.LatestAsync(repo.Root, group, host, CancellationToken.None))!;
        _ = await repo.GitAsync(SwitchBranch, "-c", "after-seal");
        await Assert.That(() => GroupCheckpoints.RestoreAsync(repo.Root, group, host, checkpoint.Id, false, CancellationToken.None)).Throws<InvalidOperationException>();
        _ = await repo.GitAsync(SwitchBranch, branch);
        await GroupCheckpoints.RestoreAsync(repo.Root, group, host, checkpoint.Id, true, CancellationToken.None);
    }
}
