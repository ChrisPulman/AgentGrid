// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks bot working directories against real isolated Git repositories.</summary>
internal sealed class BotWorkspaceTests
{
    /// <summary>The revision inspection command.</summary>
    private const string Revision = "rev-parse";

    /// <summary>Two calls retain distinct files and branches without including uncommitted source changes.</summary>
    /// <returns>The separation assertions.</returns>
    [Test]
    internal async Task CreatesIndependentCommittedWorkspaces()
    {
        using var repo = await TestRepository.CreateAsync();
        var committed = repo.Read(TestRepository.FileName);
        var head = await repo.GitAsync(Revision, "HEAD");
        repo.Write(TestRepository.FileName, "private uncommitted change\n");
        repo.Write("local-secret.txt", "untracked source data");
        var bot = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var first = await BotWorkspace.CreateAsync(repo.Root, bot, firstId, CancellationToken.None);
        var second = await BotWorkspace.CreateAsync(repo.Root, bot, Guid.NewGuid(), CancellationToken.None);
        await Assert.That(first).IsNotEqualTo(second);
        await Assert.That(Path.GetDirectoryName(first)).IsEqualTo(Path.GetDirectoryName(repo.Root));
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(first, TestRepository.FileName))).IsEqualTo(committed);
        await Assert.That(File.Exists(Path.Combine(first, "local-secret.txt"))).IsFalse();
        await Assert.That(await Git.ReadAsync(first, [Revision, "HEAD"], CancellationToken.None)).IsEqualTo(head);
        await File.WriteAllTextAsync(Path.Combine(first, TestRepository.FileName), "first bot changed this\n");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(second, TestRepository.FileName))).IsEqualTo(committed);
        await Assert.That(repo.Read(TestRepository.FileName)).Contains("private uncommitted");
        await Assert.That(await TaskWorktrees.ImportAsync(repo.Root, first, CancellationToken.None)).IsEqualTo($"agentgrid/bot-{bot:N}/{firstId:N}");
        await Assert.That(() => BotWorkspace.CreateAsync(repo.Root, bot, firstId, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(first, TestRepository.FileName))).Contains("first bot");
    }

    /// <summary>Rejects paths whose identity does not match an approved checkout root.</summary>
    /// <param name="kind">The unsafe source shape.</param>
    /// <returns>The validation refusals.</returns>
    [Test]
    [Arguments("nested")]
    [Arguments("relative")]
    [Arguments("traversal")]
    [Arguments("absent")]
    [Arguments("plain")]
    [Arguments("bare")]
    internal async Task RejectsUnapprovedSources(string kind)
    {
        using var repo = await TestRepository.CreateAsync();
        using var plain = new TestFolder();
        var nested = Directory.CreateDirectory(Path.Combine(repo.Root, "nested")).FullName;
        var path = kind switch
        {
            "nested" => nested,
            "relative" => ".",
            "traversal" => Path.Combine(repo.Root, "nested", ".."),
            "absent" => Path.Combine(repo.Root, "gone"),
            "plain" => plain.Path,
            _ => repo.Remote,
        };
        await Assert.That(() => BotWorkspace.ValidateAsync(path, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Revoked or substituted source folders cannot be used after project approval.</summary>
    /// <returns>The stale identity assertions.</returns>
    [Test]
    internal async Task RejectsRemovedRepositoryAndOccupiedInvocation()
    {
        using var repo = await TestRepository.CreateAsync();
        var bot = Guid.NewGuid();
        var task = Guid.NewGuid();
        var occupied = Path.Combine(Path.GetDirectoryName(repo.Root)!, $"agentgrid-bot-{bot:N}-{task:N}");
        _ = Directory.CreateDirectory(occupied);
        var retained = Path.Combine(occupied, "keep.txt");
        await File.WriteAllTextAsync(retained, "owner data");
        await Assert.That(() => BotWorkspace.CreateAsync(repo.Root, bot, task, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(await File.ReadAllTextAsync(retained)).IsEqualTo("owner data");
        Directory.Move(Path.Combine(repo.Root, ".git"), Path.Combine(repo.Root, "old-git"));
        await Assert.That(() => BotWorkspace.CreateAsync(repo.Root, bot, Guid.NewGuid(), CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Rejects redirected source paths and redirects in their ancestors.</summary>
    /// <returns>The link assertions.</returns>
    [Test]
    internal async Task RejectsLinkedSourceAndAncestor()
    {
        using var repo = await TestRepository.CreateAsync();
        var parent = Path.GetDirectoryName(repo.Root)!;
        var alias = Path.Combine(parent, "alias");
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo("cmd.exe", ["/d", "/c", "mklink", "/J", alias, parent])
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            await Assert.That((await ToolProcess.RunAsync(start, CancellationToken.None)).Code).IsEqualTo(0);
        }
        else
        {
            _ = Directory.CreateSymbolicLink(alias, parent);
        }

        try
        {
            await Assert.That(() => BotWorkspace.ValidateAsync(alias, CancellationToken.None)).Throws<InvalidOperationException>();
            var path = Path.Combine(alias, Path.GetFileName(repo.Root));
            await Assert.That(() => BotWorkspace.CreateAsync(path, Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None)).Throws<InvalidOperationException>();
        }
        finally
        {
            Directory.Delete(alias);
        }
    }

    /// <summary>A canceled invocation or missing identity creates no worktree.</summary>
    /// <returns>The cancellation assertions.</returns>
    [Test]
    internal async Task RejectsMissingIdentityAndCanceledStart()
    {
        using var repo = await TestRepository.CreateAsync();
        await Assert.That(() => BotWorkspace.CreateAsync(repo.Root, Guid.Empty, Guid.NewGuid(), CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => BotWorkspace.CreateAsync(repo.Root, Guid.NewGuid(), Guid.Empty, CancellationToken.None)).Throws<InvalidOperationException>();
        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        await Assert.That(() => BotWorkspace.CreateAsync(repo.Root, Guid.NewGuid(), Guid.NewGuid(), source.Token)).Throws<OperationCanceledException>();
        await Assert.That(await repo.GitAsync("branch", "--list", "agentgrid/bot-*")).IsEmpty();
    }
}
