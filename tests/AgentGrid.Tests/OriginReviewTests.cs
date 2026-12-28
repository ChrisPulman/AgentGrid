// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks the evidence chain against actual merges, saves and history changes.</summary>
internal sealed class OriginReviewTests
{
    /// <summary>The switch test value.</summary>
    private const string Switch = "switch";

    /// <summary>The changed path.</summary>
    private const string PathName = TestRepository.FileName;

    /// <summary>The worker version.</summary>
    private const string Returned = "one\nworker\nthree\n";

    /// <summary>Shows multiple contributors and breaks the chain after an external write.</summary>
    /// <returns>The review checks.</returns>
    [Test]
    internal async Task FollowsMergeThenEditorSave()
    {
        using var repo = await TestRepository.CreateAsync();
        await OriginStore.SetEnabledAsync(repo.Root, true, CancellationToken.None);
        try
        {
            var start = await repo.GitAsync("rev-parse", "HEAD");
            var initial = repo.Read(PathName);
            repo.Write(PathName, Returned);
            var result = await Snapshot.RecordAsync(repo.Root, start, CancellationToken.None);
            repo.Write(PathName, initial);
            var actor = new OriginActor(Guid.NewGuid(), Guid.NewGuid(), "Test worker");
            _ = await Merging.MergeAsync(repo.Root, "review", start, result, CancellationToken.None, actor);
            await WorkspaceFiles.SaveAsync(repo.Root, PathName, Returned, $"{Returned}human\n", CancellationToken.None);
            var rows = await OriginReview.ReadAsync(repo.Root, [PathName], CancellationToken.None);
            const int contributors = 2;
            await Assert.That(rows.Length).IsEqualTo(contributors);
            await Assert.That(rows[0].Kind).IsEqualTo("Human");
            await Assert.That(rows[1].Actor).IsEqualTo(actor.Worker);
            await Assert.That(rows[1].Task).IsEqualTo(actor.TaskId.ToString("D"));
            await Assert.That(rows[1].Evidence).Contains(actor.RunId.ToString("D"));
            repo.Write(PathName, "written outside the editor\n");
            rows = await OriginReview.ReadAsync(repo.Root, [PathName], CancellationToken.None);
            await Assert.That(rows).HasSingleItem();
            await Assert.That(rows[0].Kind).IsEqualTo("Unknown");
            await Assert.That(rows[0].Evidence).Contains("External writes");
        }
        finally
        {
            await OriginStore.SetEnabledAsync(repo.Root, false, CancellationToken.None);
        }
    }

    /// <summary>Hosted jobs preserve the task across initial and resumed local branch merges.</summary>
    /// <returns>The local remote verification.</returns>
    [Test]
    internal async Task HostedMergesCarryTaskIdentity()
    {
        const string branch = "hosted-worker";
        const string session = "hosted-session";
        using var cloud = await CloudRepository.CreateAsync();
        var root = cloud.Project.Root;
        var task = Guid.NewGuid();
        await OriginStore.SetEnabledAsync(root, true, CancellationToken.None);
        try
        {
            foreach (var previous in new[] { string.Empty, session })
            {
                var request = cloud.CreateRun(previous) with { TaskId = task, AgentName = "Codex Cloud" };
                var project = await CloudProject.OpenAsync(request, CancellationToken.None);
                await cloud.PushAsync(branch, $"Result {previous}\n");
                _ = await project.MergeAsync(branch, session, CancellationToken.None);
                var rows = await OriginReview.ReadAsync(root, [CloudRepository.NewFile], CancellationToken.None);
                await Assert.That(rows[0].Task).IsEqualTo(task.ToString("D"));
                await Assert.That(rows[0].Actor).Contains(request.AgentName);
                await Assert.That(rows[0].Evidence).Contains(request.RunId.ToString("D"));
            }
        }
        finally
        {
            await OriginStore.SetEnabledAsync(root, false, CancellationToken.None);
        }
    }

    /// <summary>A real rebase can retain the same working bytes but changes the basis for attribution.</summary>
    /// <returns>The ambiguity checks.</returns>
    [Test]
    internal async Task RebasedWorkRequiresReview()
    {
        using var repo = await TestRepository.CreateAsync();
        _ = await repo.GitAsync(Switch, "-c", "topic");
        repo.Write("topic.txt", "feature");
        _ = await repo.CommitAsync("feature", "topic.txt");
        _ = await repo.GitAsync(Switch, "main");
        repo.Write("other.txt", "upstream");
        _ = await repo.CommitAsync("upstream", "other.txt");
        _ = await repo.GitAsync(Switch, "topic");
        await OriginStore.SetEnabledAsync(repo.Root, true, CancellationToken.None);
        try
        {
            await WorkspaceFiles.SaveAsync(repo.Root, PathName, repo.Read(PathName), Returned, CancellationToken.None);
            _ = await repo.GitAsync("rebase", "--autostash", "main");
            await Assert.That(repo.Read(PathName)).IsEqualTo(Returned);
            var rows = await OriginReview.ReadAsync(repo.Root, [PathName], CancellationToken.None);
            await Assert.That(rows).HasSingleItem();
            await Assert.That(rows[0].Kind).IsEqualTo("Ambiguous");
            await Assert.That(rows[0].Evidence).Contains("rebase");
        }
        finally
        {
            await OriginStore.SetEnabledAsync(repo.Root, false, CancellationToken.None);
        }
    }
}
