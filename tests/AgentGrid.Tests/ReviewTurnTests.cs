// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks immutable local turn comparison against real repositories.</summary>
internal sealed class ReviewTurnTests
{
    /// <summary>Reviews the dirty starting state and completed bytes after further edits.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PreservesDirtyBaselineAndIndex()
    {
        using var repository = await TestRepository.CreateAsync();
        var host = Guid.NewGuid();
        repository.Write(TestRepository.FileName, "dirty baseline\n");
        _ = await repository.GitAsync("add", TestRepository.FileName);
        var index = await repository.GitAsync("diff", "--cached");
        var id = await TurnCheckpoints.BeginAsync(repository.Root, Guid.NewGuid(), "private history", CancellationToken.None, host);
        repository.Write(TestRepository.FileName, "completed edit\n");
        await TurnCheckpoints.CompleteAsync(repository.Root, id, CancellationToken.None);
        repository.Write(TestRepository.FileName, "later user edit\n");
        var turns = await ReviewTurns.ListAsync(repository.Root, host, CancellationToken.None);
        var diff = await ReviewTurns.CompareAsync(repository.Root, host, turns[0], TestRepository.FileName, false, CancellationToken.None);
        await Assert.That(turns).HasSingleItem();
        await Assert.That(turns[0].Label.Contains("private history", StringComparison.Ordinal)).IsFalse();
        await Assert.That(Encoding.UTF8.GetString(diff.Before!)).IsEqualTo("dirty baseline\n");
        await Assert.That(Encoding.UTF8.GetString(diff.After!)).IsEqualTo("completed edit\n");
        await Assert.That(diff.Patch).Contains("-dirty baseline");
        await Assert.That(diff.Patch).Contains("+completed edit");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(repository.Root, TestRepository.FileName))).IsEqualTo("later user edit\n");
        await Assert.That(await repository.GitAsync("diff", "--cached")).IsEqualTo(index);
    }

    /// <summary>Only the originating host and exact task identity can review a retained turn.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsForeignAndRemovedSelections()
    {
        using var repository = await TestRepository.CreateAsync();
        var host = Guid.NewGuid();
        var id = await TurnCheckpoints.BeginAsync(repository.Root, Guid.NewGuid(), string.Empty, CancellationToken.None, host);
        repository.Write(TestRepository.FileName, "completed\n");
        await TurnCheckpoints.CompleteAsync(repository.Root, id, CancellationToken.None);
        var turns = await ReviewTurns.ListAsync(repository.Root, host, CancellationToken.None);
        await Assert.That(await ReviewTurns.ListAsync(repository.Root, Guid.NewGuid(), CancellationToken.None)).IsEmpty();
        await Assert.That(() => ReviewTurns.CompareAsync(repository.Root, Guid.NewGuid(), turns[0], TestRepository.FileName, false, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(() => ReviewTurns.CompareAsync(repository.Root, host, turns[0] with { TaskId = Guid.NewGuid() }, TestRepository.FileName, false, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(() => ReviewTurns.CompareAsync(repository.Root, host, turns[0] with { Paths = [] }, TestRepository.FileName, false, CancellationToken.None))
            .Throws<InvalidOperationException>();
        var git = await repository.GitAsync("rev-parse", "--absolute-git-dir");
        File.Delete(Path.Combine(git.Trim(), "agentgrid-turns", $"{id:N}.json"));
        await Assert.That(() => ReviewTurns.CompareAsync(repository.Root, host, turns[0], TestRepository.FileName, false, CancellationToken.None))
            .Throws<InvalidOperationException>();
    }

    /// <summary>Whitespace affects the patch only when the user requests exact comparison.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SupportsWhitespaceModesAndCompletedGroups()
    {
        using var repository = await TestRepository.CreateAsync();
        var host = Guid.NewGuid();
        repository.Write(TestRepository.FileName, "one two\n");
        var group = Guid.NewGuid();
        await GroupCheckpoints.BeginAsync(repository.Root, group, host, CancellationToken.None);
        await Assert.That(await ReviewTurns.ListAsync(repository.Root, host, CancellationToken.None)).IsEmpty();
        repository.Write(TestRepository.FileName, "one  two\n");
        await GroupCheckpoints.SealAsync(repository.Root, group, host, CancellationToken.None);
        var turns = await ReviewTurns.ListAsync(repository.Root, host, CancellationToken.None);
        var exact = await ReviewTurns.CompareAsync(repository.Root, host, turns[0], TestRepository.FileName, false, CancellationToken.None);
        var ignored = await ReviewTurns.CompareAsync(repository.Root, host, turns[0], TestRepository.FileName, true, CancellationToken.None);
        await Assert.That(turns[0].TaskId).IsEqualTo(group);
        await Assert.That(exact.Patch).Contains("+one  two");
        await Assert.That(ignored.Patch).IsEmpty();
    }
}
