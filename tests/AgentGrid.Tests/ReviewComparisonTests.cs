// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises comparisons using real disposable Git repositories.</summary>
internal sealed class ReviewComparisonTests
{
    /// <summary>The review-base test identifier.</summary>
    private const string BaseTag = "review-base";

    /// <summary>Whitespace affects text patches while literal paths and raw bytes survive.</summary>
    /// <returns>The comparison assertions.</returns>
    [Test]
    internal async Task ComparesTrackedWorktreeAndRejectsDrift()
    {
        using var repo = await TestRepository.CreateAsync();
        repo.Write(TestRepository.FileName, "one  \ntwo\nthree\n");
        repo.Write("untracked.txt", "not included");
        var comparison = await ReviewComparisons.CompareAsync(repo.Root, "origin/main", true, false, CancellationToken.None);
        await Assert.That(comparison.Paths.Length).IsEqualTo(1);
        await Assert.That(comparison.Paths[0]).IsEqualTo(TestRepository.FileName);
        await Assert.That(comparison.Patch).Contains("+one  ");
        var whitespace = await ReviewComparisons.CompareAsync(repo.Root, "HEAD", true, true, CancellationToken.None);
        await Assert.That(whitespace.Patch).IsEmpty();
        var pair = await ReviewComparisons.PairAsync(repo.Root, comparison, TestRepository.FileName, CancellationToken.None);
        await Assert.That(Encoding.UTF8.GetString(pair.Before!)).IsEqualTo("one\ntwo\nthree\n");
        await Assert.That(Encoding.UTF8.GetString(pair.After!)).IsEqualTo(repo.Read(TestRepository.FileName));
        repo.Write(TestRepository.FileName, "changed again");
        await Assert.That(async () => await ReviewComparisons.PairAsync(repo.Root, comparison, TestRepository.FileName, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Base refs resolve once, binary files retain bytes, and deletion is explicit.</summary>
    /// <returns>The immutable pair assertions.</returns>
    [Test]
    internal async Task PinsRefAndHandlesBinaryAdditionAndDeletion()
    {
        using var repo = await TestRepository.CreateAsync();
        _ = await repo.GitAsync("tag", BaseTag);
        const string Image = "image [1].png";
        byte[] bytes = [0, 255, 128, 13, 10, 0];
        await File.WriteAllBytesAsync(Path.Combine(repo.Root, Image), bytes);
        File.Delete(Path.Combine(repo.Root, TestRepository.FileName));
        _ = await repo.GitAsync("add", "--all");
        _ = await repo.GitAsync("commit", "-m", "Add binary and delete text");
        var comparison = await ReviewComparisons.CompareAsync(repo.Root, BaseTag, false, false, CancellationToken.None);
        _ = await repo.GitAsync("tag", "--force", BaseTag);
        var image = await ReviewComparisons.PairAsync(repo.Root, comparison, Image, CancellationToken.None);
        await Assert.That(image.Before).IsNull();
        await Assert.That(Convert.ToHexString(image.After!)).IsEqualTo(Convert.ToHexString(bytes));
        var deleted = await ReviewComparisons.PairAsync(repo.Root, comparison, TestRepository.FileName, CancellationToken.None);
        await Assert.That(deleted.Before).IsNotNull();
        await Assert.That(deleted.After).IsNull();
        await Assert.That(async () => await ReviewComparisons.PairAsync(repo.Root, comparison, "../outside", CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(async () => await ReviewComparisons.CompareAsync(repo.Root, "--all", false, false, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>The graph preserves both merge parents, short refs and author/date metadata.</summary>
    /// <returns>The graph assertions.</returns>
    [Test]
    internal async Task IncludesMergeGraphAndMetadata()
    {
        using var repo = await TestRepository.CreateAsync();
        _ = await repo.GitAsync("switch", "-c", "side");
        repo.Write("side.txt", "side");
        _ = await repo.CommitAsync("Side", "side.txt");
        _ = await repo.GitAsync("switch", "main");
        repo.Write("main.txt", "main");
        _ = await repo.CommitAsync("Main", "main.txt");
        _ = await repo.GitAsync("merge", "--no-ff", "side", "-m", "Merge side");
        var graph = await ReviewComparisons.GraphAsync(repo.Root, CancellationToken.None);
        await Assert.That(graph).Contains("Merge side");
        await Assert.That(graph).Contains("side");
        await Assert.That(graph).Contains("Tester");
        await Assert.That(graph).Contains("|\\");
    }

    /// <summary>File previews have a strict bound even when Git emits a short binary marker.</summary>
    /// <returns>The size rejection assertion.</returns>
    [Test]
    internal async Task RejectsOversizedPair()
    {
        using var repo = await TestRepository.CreateAsync();
        const string Image = "large.png";
        await File.WriteAllBytesAsync(Path.Combine(repo.Root, Image), new byte[4_000_001]);
        _ = await repo.CommitAsync("Large binary", Image);
        var comparison = await ReviewComparisons.CompareAsync(repo.Root, "HEAD^", false, false, CancellationToken.None);
        await Assert.That(async () => await ReviewComparisons.PairAsync(repo.Root, comparison, Image, CancellationToken.None)).Throws<InvalidOperationException>();
    }
}
