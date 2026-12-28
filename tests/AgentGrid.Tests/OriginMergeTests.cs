// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Verifies returned worker evidence against actual Git merges and overlapping changes.</summary>
internal sealed class OriginMergeTests
{
    /// <summary>The original tracked file content.</summary>
    private const string Initial = "one\ntwo\nthree\n";

    /// <summary>The worker's returned edit.</summary>
    private const string WorkerText = "one\nworker edit\nthree\n";

    /// <summary>A file created by the worker.</summary>
    private const string Added = "new worker.txt";

    /// <summary>The revision command.</summary>
    private const string Revision = "rev-parse";

    /// <summary>A worker name for evidence.</summary>
    private const string WorkerName = "Worker";

    /// <summary>Captures real before and after blobs and marks overlapping writes ambiguous.</summary>
    /// <param name="overlap">Whether the user's checkout changed the same line.</param>
    /// <returns>The merge and evidence checks.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task TracksMergedWorkerAndConflicts(bool overlap)
    {
        using var repo = await TestRepository.CreateAsync();
        await OriginStore.SetEnabledAsync(repo.Root, true, CancellationToken.None);
        var start = await repo.GitAsync(Revision, "HEAD");
        repo.Write(TestRepository.FileName, WorkerText);
        var result = await Snapshot.RecordAsync(repo.Root, start, CancellationToken.None);
        repo.Write(TestRepository.FileName, overlap ? "one\nexternal edit\nthree\n" : Initial);
        var before = await repo.GitAsync("hash-object", "--path", TestRepository.FileName, TestRepository.FileName);
        var actor = new OriginActor(Guid.NewGuid(), Guid.NewGuid(), "Codex · host/provider · task-1");
        var text = await Merging.MergeAsync(repo.Root, "origin-test", start, result, CancellationToken.None, actor);
        var evidence = await OriginStore.ReadAsync(repo.Root, CancellationToken.None);
        await Assert.That(evidence).HasSingleItem();
        var item = evidence[0];
        await Assert.That(item.Path).IsEqualTo(TestRepository.FileName);
        await Assert.That(item.Before).IsEqualTo(before);
        await Assert.That(item.After).IsEqualTo(await repo.GitAsync("hash-object", "--path", TestRepository.FileName, TestRepository.FileName));
        await Assert.That(item.Head).IsEqualTo(start);
        await Assert.That(item.TaskId).IsEqualTo(actor.TaskId);
        await Assert.That(item.RunId).IsEqualTo(actor.RunId);
        await Assert.That(item.Worker).IsEqualTo(actor.Worker);
        await Assert.That(item.Conflict).IsEqualTo(overlap);
        var rows = await OriginReview.ReadAsync(repo.Root, [TestRepository.FileName], CancellationToken.None);
        await Assert.That(rows[0].Kind).IsEqualTo(overlap ? "Ambiguous" : WorkerName);
        await Assert.That(text).Contains("Merged into the project");
        await Assert.That(repo.Read(TestRepository.FileName)).Contains("worker edit");
        await OriginStore.SetEnabledAsync(repo.Root, false, CancellationToken.None);
    }

    /// <summary>New and deleted paths use explicit absent blob identities.</summary>
    /// <returns>The addition and deletion evidence.</returns>
    [Test]
    internal async Task TracksAddedAndDeletedFiles()
    {
        using var repo = await TestRepository.CreateAsync();
        await OriginStore.SetEnabledAsync(repo.Root, true, CancellationToken.None);
        var start = await repo.GitAsync(Revision, "HEAD");
        var original = await repo.GitAsync(Revision, $"HEAD:{TestRepository.FileName}");
        File.Delete(Path.Combine(repo.Root, TestRepository.FileName));
        repo.Write(Added, WorkerText);
        var result = await Snapshot.RecordAsync(repo.Root, start, CancellationToken.None);
        File.Delete(Path.Combine(repo.Root, Added));
        repo.Write(TestRepository.FileName, Initial);
        var actor = new OriginActor(Guid.NewGuid(), Guid.NewGuid(), WorkerName);
        _ = await Merging.MergeAsync(repo.Root, "origin-paths", start, result, CancellationToken.None, actor);
        var events = await OriginStore.ReadAsync(repo.Root, CancellationToken.None);
        const int expectedPaths = 2;
        await Assert.That(events.Length).IsEqualTo(expectedPaths);
        var added = Array.Find(events, static item => item.Path == Added)!;
        var deleted = Array.Find(events, static item => item.Path == TestRepository.FileName)!;
        await Assert.That(added.Before).IsEmpty();
        await Assert.That(added.After).IsNotEmpty();
        await Assert.That(deleted.Before).IsEqualTo(original);
        await Assert.That(deleted.After).IsEmpty();
        await Assert.That(File.Exists(Path.Combine(repo.Root, TestRepository.FileName))).IsFalse();
        await Assert.That(repo.Read(Added)).IsEqualTo(WorkerText);
        await OriginStore.SetEnabledAsync(repo.Root, false, CancellationToken.None);
    }

    /// <summary>Disabled collection still applies the worker's changes successfully.</summary>
    /// <returns>The opt-out and merge checks.</returns>
    [Test]
    internal async Task DisabledCollectionKeepsMergeWorking()
    {
        using var repo = await TestRepository.CreateAsync();
        var start = await repo.GitAsync(Revision, "HEAD");
        repo.Write(TestRepository.FileName, WorkerText);
        var result = await Snapshot.RecordAsync(repo.Root, start, CancellationToken.None);
        repo.Write(TestRepository.FileName, Initial);
        var actor = new OriginActor(Guid.NewGuid(), Guid.NewGuid(), WorkerName);
        var text = await Merging.MergeAsync(repo.Root, "origin-disabled", start, result, CancellationToken.None, actor);
        await Assert.That(text).DoesNotContain("Attribution capture incomplete");
        await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo(WorkerText);
        await Assert.That(await OriginStore.ReadAsync(repo.Root, CancellationToken.None)).IsEmpty();
        await OriginStore.SetEnabledAsync(repo.Root, false, CancellationToken.None);
    }

    /// <summary>Unavailable evidence is reported without claiming capture or altering files.</summary>
    /// <returns>The failed capture warning.</returns>
    [Test]
    internal async Task ReportsCaptureFailure()
    {
        using var repo = await TestRepository.CreateAsync();
        await OriginStore.SetEnabledAsync(repo.Root, true, CancellationToken.None);
        var actor = new OriginActor(Guid.NewGuid(), Guid.NewGuid(), WorkerName);
        var text = await OriginMerge.RecordAsync(repo.Root, "missing-start", "missing-before", "missing-after", [], actor, CancellationToken.None);
        await Assert.That(text).Contains("Attribution capture incomplete");
        await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo(Initial);
        await Assert.That(await OriginStore.ReadAsync(repo.Root, CancellationToken.None)).IsEmpty();
        await OriginStore.SetEnabledAsync(repo.Root, false, CancellationToken.None);
    }
}
