// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks that separate tasks returning to one checkout preserve each other's work.</summary>
internal sealed class ParallelProjectMergeTests
{
    /// <summary>Concurrent returns merge nonoverlapping edits in one file and preserve the user's index.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ConcurrentReturnsPreserveBothChangesAndStagedFiles()
    {
        using var repo = await TestRepository.CreateAsync();
        const string Shared = "shared.txt";
        const string mergeName = "merge";
        const int lineCount = 20;
        var lines = new string[lineCount];
        for (var index = 0; index < lines.Length; index++)
        {
            lines[index] = $"line {index}\n";
        }

        var original = string.Concat(lines);
        repo.Write(Shared, original);
        _ = await repo.CommitAsync("Shared baseline", Shared);
        var start = await Snapshot.RecordAsync(repo.Root, string.Empty, CancellationToken.None);
        lines[0] = "first worker\n";
        repo.Write(Shared, string.Concat(lines));
        var first = await Snapshot.RecordAsync(repo.Root, start, CancellationToken.None);
        lines[0] = "line 0\n";
        lines[^1] = "second worker\n";
        repo.Write(Shared, string.Concat(lines));
        var second = await Snapshot.RecordAsync(repo.Root, start, CancellationToken.None);
        repo.Write(Shared, original);
        repo.Write(TestRepository.FileName, "staged user content\n");
        _ = await repo.GitAsync("add", "--", TestRepository.FileName);
        var staged = await repo.GitAsync("diff", "--cached");
        repo.Write(TestRepository.FileName, "local\n");
        await repo.HoldAsync("local");
        var firstMerge = Merging.MergeAsync(repo.Root, mergeName, start, first, CancellationToken.None);
        Task<string>? secondMerge = null;
        try
        {
            await repo.WaitForHeldAsync();
            await Assert.That(ProjectFolders.Gate(repo.Root).CurrentCount).IsEqualTo(0);
            secondMerge = Merging.MergeAsync(repo.Root, mergeName, start, second, CancellationToken.None);
            using var canceled = new CancellationTokenSource();
            var waiting = Merging.MergeAsync(repo.Root, mergeName, start, second, canceled.Token);
            await canceled.CancelAsync();
            await Assert.That(async () => await waiting).Throws<OperationCanceledException>();
        }
        finally
        {
            repo.Release();
            _ = await firstMerge;
            if (secondMerge is not null)
            {
                _ = await secondMerge;
            }
        }

        lines[0] = "first worker\n";
        await Assert.That(repo.Read(Shared)).IsEqualTo(string.Concat(lines));
        await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo("local\n");
        await Assert.That(await repo.GitAsync("diff", "--cached")).IsEqualTo(staged);
        await Assert.That(await repo.GitAsync("for-each-ref", "refs/agentgrid")).IsEmpty();
    }
}
