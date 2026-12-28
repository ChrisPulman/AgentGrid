// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises candidate selection against disposable Git repositories.</summary>
internal sealed class CandidateReviewTests
{
    /// <summary>Reads an exact Git object identifier.</summary>
    private const string RevisionCommand = "rev-parse";

    /// <summary>The file added by a candidate.</summary>
    private const string Added = "new file.txt";

    /// <summary>The proposed contents.</summary>
    private const string Proposal = "chosen proposal\n";

    /// <summary>Only the reviewed candidate is staged and both worktrees survive.</summary>
    /// <returns>The comparison assertions.</returns>
    [Test]
    internal async Task StagesOnlyReviewedCandidate()
    {
        using var repo = await TestRepository.CreateAsync();
        var source = await repo.RunAsync(ProjectAction.PrepareComparison);
        await Assert.That(source.Problem).IsEmpty();
        var first = await CreateAsync(repo, source);
        var second = await CreateAsync(repo, source);
        await File.WriteAllTextAsync(Path.Combine(first.Target, TestRepository.FileName), Proposal);
        _ = await Git.ReadAsync(first.Target, ["commit", "-am", "first proposal"], CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(first.Target, Added), Proposal);
        await File.WriteAllTextAsync(Path.Combine(second.Target, Added), "alternative");
        var preview = await RunAsync(repo, first);
        await Assert.That(preview.Problem).IsEmpty();
        await Assert.That(preview.Text).Contains(TestRepository.FileName);
        await Assert.That(preview.Text).Contains(Added);
        await Assert.That(await repo.GitAsync("status", "--porcelain")).IsEmpty();
        var apply = first with { Action = ProjectAction.ApplyCandidate, CandidateTree = preview.CandidateTree };
        var result = await RunAsync(repo, apply);
        await Assert.That(result.Problem).IsEmpty();
        await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo(Proposal);
        await Assert.That(repo.Read(Added)).IsEqualTo(Proposal);
        await Assert.That(await repo.GitAsync("write-tree")).IsEqualTo(preview.CandidateTree);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(second.Target, Added))).IsEqualTo("alternative");
        await Assert.That(File.Exists(Path.Combine(first.Target, Added))).IsTrue();
    }

    /// <summary>A failed second dispatch cannot silently run against a newer revision or remove a sibling.</summary>
    /// <returns>The pinned revision and partial failure assertions.</returns>
    [Test]
    internal async Task KeepsFirstCandidateWhenSourceAdvances()
    {
        using var repo = await TestRepository.CreateAsync();
        var source = await repo.RunAsync(ProjectAction.PrepareComparison);
        var first = await CreateAsync(repo, source);
        var original = await repo.GitAsync(RevisionCommand, "HEAD");
        repo.Write(TestRepository.FileName, Proposal);
        _ = await repo.CommitAsync("Advance source", TestRepository.FileName);
        await Assert.That(await repo.GitAsync(RevisionCommand, "HEAD")).IsNotEqualTo(original);
        var next = first with
        {
            Action = ProjectAction.CreateCandidate,
            Target = $"{first.Target}-next",
            Name = $"{BranchWorktrees.Prefix}{Guid.NewGuid():N}",
        };
        var result = await RunAsync(repo, next);
        await Assert.That(result.Problem).Contains("commit changed");
        await Assert.That(Directory.Exists(next.Target)).IsFalse();
        await Assert.That(await Git.ReadAsync(first.Target, [RevisionCommand, "HEAD"], CancellationToken.None)).IsEqualTo(original);
    }

    /// <summary>Unreviewable changes must never be staged.</summary>
    /// <returns>The preview limits and empty tree assertions.</returns>
    [Test]
    internal async Task RejectsEmptyAndOversizedCandidates()
    {
        using var repo = await TestRepository.CreateAsync();
        var source = await repo.RunAsync(ProjectAction.PrepareComparison);
        var command = await CreateAsync(repo, source);
        var empty = await RunAsync(repo, command);
        await Assert.That(empty.Text).IsEmpty();
        var result = await RunAsync(repo, command with { Action = ProjectAction.ApplyCandidate, CandidateTree = empty.CandidateTree });
        await Assert.That(result.Problem).Contains("no changes");
        const int Oversize = 400_001;
        await File.WriteAllTextAsync(Path.Combine(command.Target, Added), new string('x', Oversize));
        var oversized = await RunAsync(repo, command);
        await Assert.That(oversized.Problem).Contains("too large");
        await Assert.That(oversized.CandidateTree).IsEmpty();
        await Assert.That(await repo.GitAsync("status", "--porcelain")).IsEmpty();
    }

    /// <summary>Source and candidate changes invalidate approval.</summary>
    /// <param name="change">The change after review.</param>
    /// <returns>The refusal assertions.</returns>
    [Test]
    [Arguments("source")]
    [Arguments("candidate")]
    [Arguments("branch")]
    [Arguments("ignored")]
    [Arguments("busy")]
    [Arguments("read-only")]
    internal async Task RefusesStaleOrUnsafeApply(string change)
    {
        using var repo = await TestRepository.CreateAsync();
        var source = await repo.RunAsync(ProjectAction.PrepareComparison);
        var command = await CreateAsync(repo, source);
        await File.WriteAllTextAsync(Path.Combine(command.Target, Added), Proposal);
        _ = await Git.ReadAsync(command.Target, ["add", "--", Added], CancellationToken.None);
        var preview = await RunAsync(repo, command);
        await Assert.That(preview.Problem).IsEmpty();
        var apply = command with { Action = ProjectAction.ApplyCandidate, CandidateTree = preview.CandidateTree };
        const string Different = "keep my edits";
        switch (change)
        {
            case "source":
            {
                repo.Write(TestRepository.FileName, Different);
                break;
            }

            case "candidate":
            {
                await File.WriteAllTextAsync(Path.Combine(command.Target, Added), Different);
                break;
            }

            case "branch":
            {
                _ = await repo.GitAsync("switch", "-c", "another");
                break;
            }

            case "ignored":
            {
                repo.Write(".git/info/exclude", $"/{Added}\n");
                repo.Write(Added, Different);
                break;
            }
        }

        var service = new ProjectService(Path.GetTempPath, isBusy: () => change == "busy");
        var permission = change == "read-only" ? PermissionLevel.ReadOnly : PermissionLevel.AutoEdit;
        var result = await service.RunAsync(apply, permission, CancellationToken.None);
        await Assert.That(result.Problem).IsNotEmpty();
        await Assert.That(await repo.GitAsync("diff", "--cached")).IsEmpty();
        if (change == "ignored")
        {
            await Assert.That(repo.Read(Added)).IsEqualTo(Different);
        }
        else
        {
            await Assert.That(File.Exists(Path.Combine(repo.Root, Added))).IsFalse();
        }
    }

    /// <summary>Creates one candidate pinned to the original revision.</summary>
    /// <param name="repo">The test repository.</param>
    /// <param name="source">The captured branch.</param>
    /// <returns>The review command.</returns>
    private static async Task<ProjectCommand> CreateAsync(TestRepository repo, ProjectAnswer source)
    {
        var id = Guid.NewGuid().ToString("N");
        var command = new ProjectCommand(ProjectAction.CreateCandidate, repo.Root)
        {
            Name = $"{BranchWorktrees.Prefix}{id}",
            Target = Path.Combine(Path.GetDirectoryName(repo.Root)!, id),
            ComparisonBase = source.ComparisonBase,
        };
        var answer = await RunAsync(repo, command);
        await Assert.That(answer.Problem).IsEmpty();
        return command with { Action = ProjectAction.PreviewCandidate };
    }

    /// <summary>Runs a project command with edit permission.</summary>
    /// <param name="repo">The test repository.</param>
    /// <param name="command">The operation.</param>
    /// <returns>The host reply.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<ProjectAnswer> RunAsync(TestRepository repo, ProjectCommand command) =>
        repo.Service.RunAsync(command, PermissionLevel.AutoEdit, CancellationToken.None);
}
