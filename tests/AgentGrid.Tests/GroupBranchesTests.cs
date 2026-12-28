// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Verifies group branch alignment against real disposable Git repositories.</summary>
internal sealed class GroupBranchesTests
{
    /// <summary>The rev-parse fixture value.</summary>
    private const string ReadRevision = "rev-parse";

    /// <summary>The nested fixture value.</summary>
    private const string NestedName = "nested";

    /// <summary>The selected group branch.</summary>
    private const string Branch = "groups/example";

    /// <summary>Creates missing local branches at HEAD and switches existing branches without resetting them.</summary>
    /// <returns>The branch and content assertions.</returns>
    [Test]
    internal async Task CreatesAndSwitchesExactLocalBranches()
    {
        using var repo = await TestRepository.CreateAsync();
        var original = await repo.GitAsync(ReadRevision, "HEAD");
        await Assert.That(await GroupBranches.ReadAsync(repo.Root, CancellationToken.None)).IsEqualTo("main");
        await GroupBranches.AlignAsync(repo.Root, Branch, CancellationToken.None);
        await Assert.That(await repo.GitAsync(ReadRevision, "HEAD")).IsEqualTo(original);
        repo.Write(TestRepository.FileName, "group content\n");
        _ = await repo.CommitAsync("Group change", TestRepository.FileName);
        var retained = await repo.GitAsync(ReadRevision, "HEAD");
        await GroupBranches.AlignAsync(repo.Root, "main", CancellationToken.None);
        await GroupBranches.AlignAsync(repo.Root, Branch, CancellationToken.None);
        await Assert.That(await repo.GitAsync(ReadRevision, "HEAD")).IsEqualTo(retained);
        await Assert.That(await GroupBranches.ReadAsync(repo.Root, CancellationToken.None)).IsEqualTo(Branch);
        await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo("group content\n");
    }

    /// <summary>Aligning the current branch preserves dirty files without requiring a checkout.</summary>
    /// <returns>The idempotence assertions.</returns>
    [Test]
    internal async Task CurrentBranchAlignmentIsIdempotent()
    {
        using var repo = await TestRepository.CreateAsync();
        repo.Write(TestRepository.FileName, "kept");
        await GroupBranches.AlignAsync(repo.Root, "main", CancellationToken.None);
        await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo("kept");
    }

    /// <summary>Every content category blocks branch switching before a branch is created.</summary>
    /// <param name="kind">The content category.</param>
    /// <returns>The preservation assertions.</returns>
    [Test]
    [Arguments("tracked")]
    [Arguments("staged")]
    [Arguments("untracked")]
    [Arguments("ignored")]
    [Arguments("skip")]
    [Arguments("assume")]
    internal async Task RefusesDirtyCheckouts(string kind)
    {
        using var repo = await TestRepository.CreateAsync();
        var name = kind is "ignored" or "untracked" ? ".kept.log" : TestRepository.FileName;
        if (kind == "ignored")
        {
            repo.Write(".git/info/exclude", $"{name}\n");
        }

        if (kind is "skip" or "assume")
        {
            _ = await repo.GitAsync("update-index", kind == "skip" ? "--skip-worktree" : "--assume-unchanged", "--", name);
        }

        repo.Write(name, "kept");
        if (kind == "staged")
        {
            _ = await repo.GitAsync("add", "--", name);
        }

        await Assert.That(async () => await GroupBranches.AlignAsync(repo.Root, Branch, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(repo.Read(name)).IsEqualTo("kept");
        await Assert.That(await repo.GitAsync("branch", "--list", Branch)).IsEmpty();
        await Assert.That(await GroupBranches.ReadAsync(repo.Root, CancellationToken.None)).IsEqualTo("main");
    }

    /// <summary>Plain folders remain plain and missing paths cannot be mistaken for them.</summary>
    /// <returns>The folder assertions.</returns>
    [Test]
    internal async Task RecognizesOnlyExistingPlainDirectories()
    {
        using var folder = new TestFolder();
        await Assert.That(await GroupBranches.ReadAsync(folder.Path, CancellationToken.None)).IsEmpty();
        await Assert.That(async () => await GroupBranches.AlignAsync(folder.Path, Branch, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(async () => await GroupBranches.ReadAsync(Path.Combine(folder.Path, "absent"), CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(Directory.Exists(Path.Combine(folder.Path, ".git"))).IsFalse();
    }

    /// <summary>Nested, detached, bare and corrupt repository identities are refused.</summary>
    /// <returns>The repository identity assertions.</returns>
    [Test]
    internal async Task RejectsInvalidRepositoryIdentities()
    {
        using var repo = await TestRepository.CreateAsync();
        var nested = Directory.CreateDirectory(Path.Combine(repo.Root, NestedName)).FullName;
        await Assert.That(async () => await GroupBranches.ReadAsync(nested, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(async () => await GroupBranches.ReadAsync(repo.Remote, CancellationToken.None)).Throws<InvalidOperationException>();
        _ = await repo.GitAsync("switch", "--detach");
        await Assert.That(async () => await GroupBranches.ReadAsync(repo.Root, CancellationToken.None)).Throws<InvalidOperationException>();
        using var folder = new TestFolder();
        await File.WriteAllTextAsync(Path.Combine(folder.Path, ".git"), "invalid metadata");
        await Assert.That(async () => await GroupBranches.ReadAsync(folder.Path, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Revision shorthand and option-like branch names never reach checkout.</summary>
    /// <param name="branch">The unsafe name.</param>
    /// <returns>The branch argument assertions.</returns>
    [Test]
    [Arguments("")]
    [Arguments("--detach")]
    [Arguments("HEAD")]
    [Arguments("refs/heads/example")]
    [Arguments("@{-1}")]
    [Arguments("example\nother")]
    internal async Task RejectsUnsafeBranches(string branch)
    {
        using var repo = await TestRepository.CreateAsync();
        await Assert.That(async () => await GroupBranches.AlignAsync(repo.Root, branch, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(await GroupBranches.ReadAsync(repo.Root, CancellationToken.None)).IsEqualTo("main");
    }

    /// <summary>Redirected roots and ancestors cannot identify a group checkout.</summary>
    /// <returns>The link assertions.</returns>
    [Test]
    internal async Task RejectsLinkedRootsAndAncestors()
    {
        using var repo = await TestRepository.CreateAsync();
        var alias = Path.Combine(Path.GetDirectoryName(repo.Root)!, "alias");
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo("cmd.exe", ["/d", "/c", "mklink", "/J", alias, repo.Root])
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            await Assert.That((await ToolProcess.RunAsync(start, CancellationToken.None)).Code).IsEqualTo(0);
        }
        else
        {
            _ = Directory.CreateSymbolicLink(alias, repo.Root);
        }

        _ = Directory.CreateDirectory(Path.Combine(repo.Root, NestedName));
        await Assert.That(async () => await GroupBranches.ReadAsync(alias, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(async () => await GroupBranches.ReadAsync(Path.Combine(alias, NestedName), CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Git helpers and checkout hooks never execute during branch alignment.</summary>
    /// <returns>The hook assertions.</returns>
    [Test]
    internal async Task DisablesCheckoutHooksAndFsmonitor()
    {
        using var repo = await TestRepository.CreateAsync();
        var sentinel = Path.Combine(Path.GetDirectoryName(repo.Root)!, "hook-ran");
        var hook = Path.Combine(repo.Root, ".git", "hooks", "post-checkout");
        var destination = sentinel.Replace('\\', '/').Replace("'", "'\\''", StringComparison.Ordinal);
        await File.WriteAllTextAsync(hook, $"#!/bin/sh\nprintf executed > '{destination}'\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        _ = await repo.GitAsync("config", "core.fsmonitor", hook);
        await GroupBranches.AlignAsync(repo.Root, Branch, CancellationToken.None);
        await GroupBranches.AlignAsync(repo.Root, "main", CancellationToken.None);
        await Assert.That(File.Exists(sentinel)).IsFalse();
    }
}
