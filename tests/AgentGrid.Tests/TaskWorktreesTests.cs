// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises task worktree identity and data preservation against real disposable repositories.</summary>
internal sealed class TaskWorktreesTests
{
    /// <summary>The ignored file scenario.</summary>
    private const string Ignored = "ignored";

    /// <summary>The explicit branch retained after cleanup.</summary>
    private const string Branch = "agentgrid/task-test";

    /// <summary>The explicit local source ref.</summary>
    private const string BaseRef = "HEAD";

    /// <summary>The command that reads a commit identity.</summary>
    private const string Revision = "rev-parse";

    /// <summary>The command that modifies index flags.</summary>
    private const string UpdateIndex = "update-index";

    /// <summary>The task's retained file contents.</summary>
    private const string Changed = "task changes\n";

    /// <summary>A file whose contents must never be removed during cleanup.</summary>
    private const string KeptFile = "keep.log";

    /// <summary>Task commits survive clean removal and reopening, independently of source advancement.</summary>
    /// <returns>The lifecycle assertions.</returns>
    [Test]
    internal async Task CreatesAtExplicitCommitAndReopensRetainedBranch()
    {
        using var repo = await TestRepository.CreateAsync();
        var original = await repo.GitAsync(Revision, BaseRef);
        repo.Write(TestRepository.FileName, "source advanced\n");
        _ = await repo.CommitAsync("Advance source", TestRepository.FileName);
        var target = Target(repo);
        var branch = await TaskWorktrees.CreateAsync(repo.Root, target, Branch, original, false, CancellationToken.None);
        await Assert.That(branch).IsEqualTo(Branch);
        await Assert.That(await Git.ReadAsync(target, [Revision, BaseRef], CancellationToken.None)).IsEqualTo(original);
        await Assert.That(await TaskWorktrees.ImportAsync(repo.Root, target, CancellationToken.None)).IsEqualTo(Branch);
        await File.WriteAllTextAsync(Path.Combine(target, TestRepository.FileName), Changed);
        _ = await Git.ReadAsync(target, ["commit", "-am", "Retain task commit"], CancellationToken.None);
        var retained = await Git.ReadAsync(target, [Revision, BaseRef], CancellationToken.None);
        await Assert.That(await TaskWorktrees.InspectAsync(repo.Root, target, Branch, CancellationToken.None)).IsEmpty();
        await TaskWorktrees.RemoveAsync(repo.Root, target, Branch, CancellationToken.None);
        await Assert.That(Directory.Exists(target)).IsFalse();
        await Assert.That(await repo.GitAsync(Revision, $"refs/heads/{Branch}")).IsEqualTo(retained);
        await TaskWorktrees.ReopenAsync(repo.Root, target, Branch, CancellationToken.None);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(target, TestRepository.FileName))).IsEqualTo(Changed);
        await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo("source advanced\n");
    }

    /// <summary>Refreshing origin resolves the chosen remote ref after the fetch, rather than using stale tracking state.</summary>
    /// <returns>The refresh assertions.</returns>
    [Test]
    internal async Task RefreshesOriginBeforeResolvingTheChosenBase()
    {
        using var repo = await TestRepository.CreateAsync();
        var original = await repo.GitAsync(Revision, BaseRef);
        repo.Write(TestRepository.FileName, Changed);
        _ = await repo.CommitAsync("New remote revision", TestRepository.FileName);
        var latest = await repo.GitAsync(Revision, BaseRef);
        _ = await repo.GitAsync("push", "origin", "main");
        _ = await repo.GitAsync("update-ref", "refs/remotes/origin/main", original);
        var target = Target(repo);
        _ = await TaskWorktrees.CreateAsync(repo.Root, target, Branch, "origin/main", true, CancellationToken.None);
        await Assert.That(await Git.ReadAsync(target, [Revision, BaseRef], CancellationToken.None)).IsEqualTo(latest);
    }

    /// <summary>Every local content category, including hidden index flags, blocks deletion.</summary>
    /// <param name="kind">The local change category.</param>
    /// <returns>The preservation assertions.</returns>
    [Test]
    [Arguments("tracked")]
    [Arguments("staged")]
    [Arguments("untracked")]
    [Arguments(Ignored)]
    [Arguments("skip")]
    [Arguments("assume")]
    internal async Task PreservesAllLocalChanges(string kind)
    {
        using var repo = await TestRepository.CreateAsync();
        var target = Target(repo);
        _ = await TaskWorktrees.CreateAsync(repo.Root, target, Branch, BaseRef, false, CancellationToken.None);
        await ChangeAsync(repo, target, kind);
        await Assert.That(await TaskWorktrees.InspectAsync(repo.Root, target, Branch, CancellationToken.None)).IsNotEmpty();
        await Assert.That(async () => await TaskWorktrees.RemoveAsync(repo.Root, target, Branch, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(Directory.Exists(target)).IsTrue();
        var name = kind is Ignored or "untracked" ? KeptFile : TestRepository.FileName;
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(target, name))).IsEqualTo(Changed);
    }

    /// <summary>Even a committed gitlink prevents no-force cleanup from traversing submodule content.</summary>
    /// <returns>The submodule preservation assertions.</returns>
    [Test]
    internal async Task PreservesSubmoduleContents()
    {
        using var repo = await TestRepository.CreateAsync();
        var target = Target(repo);
        _ = await TaskWorktrees.CreateAsync(repo.Root, target, Branch, BaseRef, false, CancellationToken.None);
        var commit = await repo.GitAsync(Revision, BaseRef);
        const string Nested = "nested";
        _ = await Git.ReadAsync(target, [UpdateIndex, "--add", "--cacheinfo", $"160000,{commit},{Nested}"], CancellationToken.None);
        _ = await Git.ReadAsync(target, ["commit", "-m", "Keep gitlink"], CancellationToken.None);
        var directory = Directory.CreateDirectory(Path.Combine(target, Nested));
        var kept = Path.Combine(directory.FullName, KeptFile);
        await File.WriteAllTextAsync(kept, Changed);
        await Assert.That(await TaskWorktrees.InspectAsync(repo.Root, target, Branch, CancellationToken.None)).Contains("submodules");
        await Assert.That(async () => await TaskWorktrees.RemoveAsync(repo.Root, target, Branch, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(await File.ReadAllTextAsync(kept)).IsEqualTo(Changed);
    }

    /// <summary>A switched branch and another repository cannot be mistaken for the retained task identity.</summary>
    /// <returns>The ownership assertions.</returns>
    [Test]
    internal async Task RejectsSwitchedAndUnrelatedWorktrees()
    {
        using var repo = await TestRepository.CreateAsync();
        using var other = await TestRepository.CreateAsync();
        var target = Target(repo);
        _ = await TaskWorktrees.CreateAsync(repo.Root, target, Branch, BaseRef, false, CancellationToken.None);
        _ = await Git.ReadAsync(target, ["switch", "-c", "different-task"], CancellationToken.None);
        await Assert.That(async () => await TaskWorktrees.RemoveAsync(repo.Root, target, Branch, CancellationToken.None)).Throws<InvalidOperationException>();
        var unrelated = Target(other);
        _ = await TaskWorktrees.CreateAsync(other.Root, unrelated, Branch, BaseRef, false, CancellationToken.None);
        await Assert.That(async () => await TaskWorktrees.ImportAsync(repo.Root, unrelated, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(Directory.Exists(target)).IsTrue();
        await Assert.That(Directory.Exists(unrelated)).IsTrue();
    }

    /// <summary>Occupied, source, ancestor and nested paths never become owned task targets.</summary>
    /// <returns>The path assertions.</returns>
    [Test]
    internal async Task RefusesOverlappingAndOccupiedTargets()
    {
        using var repo = await TestRepository.CreateAsync();
        var occupied = Directory.CreateDirectory(Target(repo)).FullName;
        var candidates = new[] { repo.Root, Path.Combine(repo.Root, "nested"), Path.GetDirectoryName(repo.Root)!, occupied };
        foreach (var target in candidates)
        {
            await Assert.That(async () => await TaskWorktrees.CreateAsync(repo.Root, target, Branch, BaseRef, false, CancellationToken.None)).Throws<InvalidOperationException>();
        }

        await Assert.That(await repo.GitAsync("branch", "--list", Branch)).IsEmpty();
        await Assert.That(repo.Read(TestRepository.FileName)).IsNotEmpty();
    }

    /// <summary>Option-like names and checkout shorthand cannot alter the intended Git operation.</summary>
    /// <param name="branch">The unsafe branch name.</param>
    /// <returns>The argument assertions.</returns>
    [Test]
    [Arguments("--detach")]
    [Arguments("HEAD")]
    [Arguments("refs/heads/task")]
    [Arguments("@{-1}")]
    [Arguments("task\nother")]
    internal async Task RejectsUnsafeBranchArguments(string branch)
    {
        using var repo = await TestRepository.CreateAsync();
        var target = Target(repo);
        await Assert.That(async () => await TaskWorktrees.CreateAsync(repo.Root, target, branch, BaseRef, false, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(Directory.Exists(target)).IsFalse();
    }

    /// <summary>A missing or option-like base cannot fall back to whichever source commit is current.</summary>
    /// <param name="baseRef">The invalid explicit base.</param>
    /// <returns>The base preservation assertions.</returns>
    [Test]
    [Arguments("")]
    [Arguments("--all")]
    [Arguments("missing-explicit-base")]
    internal async Task RejectsUnsafeOrMissingBase(string baseRef)
    {
        using var repo = await TestRepository.CreateAsync();
        var target = Target(repo);
        await Assert.That(async () => await TaskWorktrees.CreateAsync(repo.Root, target, Branch, baseRef, false, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(Directory.Exists(target)).IsFalse();
        await Assert.That(await repo.GitAsync("branch", "--list", Branch)).IsEmpty();
    }

    /// <summary>A redirected ancestor cannot hide a nested target or redirect cleanup outside its identity.</summary>
    /// <returns>The link preservation assertions.</returns>
    [Test]
    internal async Task RejectsLinkedTargetAncestors()
    {
        using var repo = await TestRepository.CreateAsync();
        var alias = Path.Combine(Path.GetDirectoryName(repo.Root)!, "source-alias");
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo("cmd.exe", ["/d", "/c", "mklink", "/J", alias, repo.Root])
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            var result = await ToolProcess.RunAsync(start, CancellationToken.None);
            await Assert.That(result.Code).IsEqualTo(0);
        }
        else
        {
            _ = Directory.CreateSymbolicLink(alias, repo.Root);
        }

        var target = Path.Combine(alias, "nested-task");
        await Assert.That(async () => await TaskWorktrees.CreateAsync(repo.Root, target, Branch, BaseRef, false, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(Directory.Exists(target)).IsFalse();
    }

    /// <summary>All new Git operations disable project checkout hooks and executable fsmonitor helpers.</summary>
    /// <returns>The no-hook execution assertions.</returns>
    [Test]
    internal async Task DisablesProjectHooksAndFsmonitor()
    {
        using var repo = await TestRepository.CreateAsync();
        var sentinel = Path.Combine(Path.GetDirectoryName(repo.Root)!, "hook-ran");
        var hook = Path.Combine(repo.Root, ".git", "hooks", "post-checkout");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
        var destination = sentinel.Replace('\\', '/').Replace("'", "'\\''", StringComparison.Ordinal);
        await File.WriteAllTextAsync(hook, $"#!/bin/sh\nprintf executed > '{destination}'\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        _ = await repo.GitAsync("config", "core.fsmonitor", hook);
        var target = Target(repo);
        _ = await TaskWorktrees.CreateAsync(repo.Root, target, Branch, BaseRef, false, CancellationToken.None);
        await TaskWorktrees.RemoveAsync(repo.Root, target, Branch, CancellationToken.None);
        await TaskWorktrees.ReopenAsync(repo.Root, target, Branch, CancellationToken.None);
        await Assert.That(await TaskWorktrees.InspectAsync(repo.Root, target, Branch, CancellationToken.None)).IsEmpty();
        await Assert.That(File.Exists(sentinel)).IsFalse();
    }

    /// <summary>Main worktrees with an external Git directory are also ineligible for import or removal.</summary>
    /// <returns>The main-worktree preservation assertions.</returns>
    [Test]
    internal async Task RejectsMainWorktreeWithSeparateGitDirectory()
    {
        using var repo = await TestRepository.CreateAsync();
        var target = Target(repo);
        _ = await TaskWorktrees.CreateAsync(repo.Root, target, Branch, BaseRef, false, CancellationToken.None);
        var metadata = Path.Combine(Path.GetDirectoryName(repo.Root)!, "main-metadata");
        _ = await repo.GitAsync("init", "--separate-git-dir", metadata, repo.Root);
        _ = await repo.GitAsync("worktree", "repair", target);
        await Assert.That(File.Exists(Path.Combine(repo.Root, ".git"))).IsTrue();
        await Assert.That(async () => await TaskWorktrees.ImportAsync(target, repo.Root, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(Directory.Exists(repo.Root)).IsTrue();
    }

    /// <summary>Returns a fresh sibling target within the fixture lifetime.</summary>
    /// <param name="repo">The owning repository fixture.</param>
    /// <returns>The independent task directory.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Target(TestRepository repo) => Path.Combine(Path.GetDirectoryName(repo.Root)!, "task-worktree");

    /// <summary>Creates one representative local change without altering the source checkout.</summary>
    /// <param name="repo">The owning repository.</param>
    /// <param name="target">The linked task worktree.</param>
    /// <param name="kind">The change category.</param>
    /// <returns>The fixture mutation.</returns>
    private static async Task ChangeAsync(TestRepository repo, string target, string kind)
    {
        if (kind == Ignored)
        {
            repo.Write(".git/info/exclude", $"{KeptFile}\n");
        }

        if (kind is "skip" or "assume")
        {
            var option = kind == "skip" ? "--skip-worktree" : "--assume-unchanged";
            _ = await Git.ReadAsync(target, [UpdateIndex, option, "--", TestRepository.FileName], CancellationToken.None);
        }

        var name = kind is Ignored or "untracked" ? KeptFile : TestRepository.FileName;
        await File.WriteAllTextAsync(Path.Combine(target, name), Changed);
        if (kind == "staged")
        {
            _ = await Git.ReadAsync(target, ["add", "--", name], CancellationToken.None);
        }
    }
}
