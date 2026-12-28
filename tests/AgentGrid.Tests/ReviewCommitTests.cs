// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks exact staged commits in disposable real repositories.</summary>
internal sealed class ReviewCommitTests
{
    /// <summary>The --name-only test identifier.</summary>
    private const string NameOnly = "--name-only";

    /// <summary>Partial staging and unrelated staged changes survive a reviewed commit.</summary>
    /// <returns>The content, identity and index assertions.</returns>
    [Test]
    internal async Task CommitsExactSelectedStageAndPreservesOtherChanges()
    {
        using var repo = await TestRepository.CreateAsync();
        const string Other = "other.txt";
        const string Staged = "staged\ntwo\nthree\n";
        const string Working = "staged\ntwo\nunstaged\n";
        repo.Write(TestRepository.FileName, Staged);
        repo.Write(Other, "other staged\n");
        _ = await repo.GitAsync("add", "--", TestRepository.FileName, Other);
        repo.Write(TestRepository.FileName, Working);
        repo.Write(Other, "other unstaged\n");
        var index = await repo.GitAsync("write-tree");
        var review = await ReviewCommits.PreviewAsync(repo.Root, TestRepository.FileName, CancellationToken.None);
        await Assert.That(review.Patch).Contains("+staged");
        var commit = await ReviewCommits.CommitAsync(repo.Root, review, "Reviewed partial change", CancellationToken.None);
        await Assert.That(await repo.GitAsync("rev-parse", "HEAD")).IsEqualTo(commit);
        await Assert.That(await repo.GitAsync("show", $"HEAD:{TestRepository.FileName}")).IsEqualTo(Staged.TrimEnd('\n'));
        await Assert.That(await repo.GitAsync("diff-tree", "--no-commit-id", NameOnly, "-r", "HEAD")).IsEqualTo(TestRepository.FileName);
        await Assert.That(await repo.GitAsync("show", "-s", "--format=%an <%ae>", "HEAD")).IsEqualTo("Tester <tester@localhost>");
        await Assert.That(await repo.GitAsync("write-tree")).IsEqualTo(index);
        await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo(Working);
        await Assert.That(repo.Read(Other)).IsEqualTo("other unstaged\n");
        await Assert.That(await repo.GitAsync("diff", "--cached", NameOnly)).IsEqualTo(Other);
    }

    /// <summary>Changes after review refuse publication and preserve the original branch.</summary>
    /// <returns>The stale-review assertions.</returns>
    [Test]
    internal async Task RejectsStaleWorkingChanges()
    {
        using var repo = await TestRepository.CreateAsync();
        repo.Write(TestRepository.FileName, "staged\n");
        _ = await repo.GitAsync("add", "--", TestRepository.FileName);
        var preview = await ReviewCommits.PreviewAsync(repo.Root, TestRepository.FileName, CancellationToken.None);
        repo.Write(TestRepository.FileName, "changed after review\n");
        await Assert.That(async () => await ReviewCommits.CommitAsync(repo.Root, preview, "Refuse stale", CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(await repo.GitAsync("rev-parse", "HEAD")).IsEqualTo(preview.Head);
    }

    /// <summary>Deleting a staged file commits its removal without resetting other entries.</summary>
    /// <returns>The deletion assertions.</returns>
    [Test]
    internal async Task CommitsStagedDeletion()
    {
        using var repo = await TestRepository.CreateAsync();
        _ = await repo.GitAsync("rm", "--", TestRepository.FileName);
        var review = await ReviewCommits.PreviewAsync(repo.Root, TestRepository.FileName, CancellationToken.None);
        _ = await ReviewCommits.CommitAsync(repo.Root, review, "Delete reviewed file", CancellationToken.None);
        await Assert.That(await repo.GitAsync("ls-tree", NameOnly, "HEAD")).IsEmpty();
        await Assert.That(await repo.GitAsync("status", "--porcelain")).IsEmpty();
    }
}
