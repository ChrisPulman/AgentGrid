// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Executes real Git commands through the same scoped configuration used by provider turns.</summary>
internal sealed class GitPublicationTests
{
    /// <summary>Git or provider argument for rev-parse.</summary>
    private const string Revision = "rev-parse";

    /// <summary>Git or provider argument for commit.</summary>
    private const string Commit = "commit";

    /// <summary>Git or provider argument for --allow-empty.</summary>
    private const string Empty = "--allow-empty";

    /// <summary>Commit metadata seen in the affected repository.</summary>
    private const string Credit = "Co-Authored-By: Claude Opus 5.6 <noreply@anthropic.com>";

    /// <summary>Verifies a real authenticated account in a throwaway checkout without pushing to GitHub.</summary>
    /// <returns>The local identity assertions.</returns>
    [Test]
    internal async Task LiveGitHubAccount()
    {
        if (Environment.GetEnvironmentVariable("AGENTGRID_TEST_GITHUB_IDENTITY") != "1")
        {
            Skip.Test("Requires an authenticated GitHub CLI.");
            return;
        }

        using var repo = await TestRepository.CreateAsync();
        _ = await repo.GitAsync("remote", "set-url", "origin", "https://github.com/ChrisPulman/AgentGrid.git");
        var token = CancellationToken.None;
        var account = await GitAccount.ResolveAsync(repo.Root, token);
        var result = await Git.PublishAsync(repo.Root, [Commit, Empty, "--signoff", "-m", "test: authenticated identity"], token);
        await Assert.That(result.Require()).Contains("test: authenticated identity");
        var metadata = await repo.GitAsync("log", "-1", "--format=%an <%ae>%n%cn <%ce>%n%B");
        var identity = $"{account.Name} <{account.Email}>";
        await Assert.That(metadata).IsEqualTo($"{identity}\n{identity}\ntest: authenticated identity\n\nSigned-off-by: {identity}");
    }

    /// <summary>A provider cannot add a trailer or change the author through ordinary Git commands.</summary>
    /// <returns>The branch and author assertions.</returns>
    [Test]
    internal async Task GuardsCommits()
    {
        using var repo = await TestRepository.CreateAsync();
        var token = CancellationToken.None;
        var before = await repo.GitAsync(Revision, "HEAD");
        var result = await Git.PublishAsync(repo.Root, [Commit, Empty, "--no-verify", "-m", "fix: repair", "-m", Credit], token);
        await Assert.That(result.IsSuccess).IsFalse();
        var other = await Git.PublishAsync(repo.Root, [Commit, Empty, "--author", "Someone <other@example.com>", "-m", "fix: ordinary message"], token);
        await Assert.That(other.IsSuccess).IsFalse();
        await Assert.That(await repo.GitAsync(Revision, "HEAD")).IsEqualTo(before);
        var valid = await Git.PublishAsync(repo.Root, [Commit, Empty, "-m", "fix: support Claude settings"], token);
        await Assert.That(valid.Require()).Contains("fix: support Claude settings");
        await Assert.That(await repo.GitAsync("log", "-1", "--format=%an %ae %cn %ce")).IsEqualTo("Tester tester@localhost Tester tester@localhost");
    }

    /// <summary>Unverified local turns can continue working but cannot create commits or push.</summary>
    /// <returns>The failed publication and unchanged branch checks.</returns>
    [Test]
    internal async Task DeniesUnverifiedProvider()
    {
        using var repo = await TestRepository.CreateAsync();
        var token = CancellationToken.None;
        var before = await repo.GitAsync(Revision, "HEAD");
        var start = new System.Diagnostics.ProcessStartInfo("git", [Commit, Empty, "-m", "test: no account"])
        {
            WorkingDirectory = repo.Root,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        GitInteraction.Configure(start);
        GitPublication.Apply(start, null);
        var result = await ToolProcess.RunAsync(start, token);
        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(await repo.GitAsync(Revision, "HEAD")).IsEqualTo(before);
    }

    /// <summary>Only the exact verified identity can certify a contribution.</summary>
    /// <returns>The commit and branch range checks.</returns>
    [Test]
    internal async Task AllowsOnlyOwnSignoff()
    {
        using var repo = await TestRepository.CreateAsync();
        var token = CancellationToken.None;
        var basis = await repo.GitAsync(Revision, "HEAD");
        var wrong = await Git.PublishAsync(repo.Root, [Commit, Empty, "-m", "test: external", "-m", "Signed-off-by: Tester <other@localhost>"], token);
        await Assert.That(wrong.IsSuccess).IsFalse();
        var own = await Git.PublishAsync(repo.Root, [Commit, Empty, "--signoff", "-m", "test: certify"], token);
        await Assert.That(own.Require()).Contains("test: certify");
        await GitPublication.VerifyAsync(repo.Root, basis, "HEAD", token);
    }

    /// <summary>Untrusted history including a clean tip cannot leak through a push or the forge review.</summary>
    /// <param name="other">Whether to inject an unrelated author instead of a trailer.</param>
    /// <returns>The push and inspection assertions.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task RejectsEarlierAttribution(bool other)
    {
        using var repo = await TestRepository.CreateAsync();
        var token = CancellationToken.None;
        var basis = await repo.GitAsync(Revision, "HEAD");
        _ = await repo.GitAsync(Commit, Empty, "-m", "test: external commit", other ? "--author" : "-m", other ? "Other <other@example.org>" : Credit);
        _ = await repo.GitAsync(Commit, Empty, "-m", "test: clean tip");
        var head = await repo.GitAsync(Revision, "HEAD");
        await Assert.That(() => GitPublication.VerifyAsync(repo.Root, basis, head, token)).Throws<InvalidOperationException>();
        var result = await Git.PublishAsync(repo.Root, ["push", "origin", "HEAD:refs/heads/main"], token);
        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(await repo.GitAsync($"--git-dir={repo.Remote}", Revision, "refs/heads/main")).IsEqualTo(basis);
    }

    /// <summary>Existing hooks run and their edits are reviewed before the branch advances.</summary>
    /// <returns>The rejection and hook preservation assertions.</returns>
    [Test]
    internal async Task ChecksOriginalHookEdits()
    {
        using var repo = await TestRepository.CreateAsync();
        var hook = Path.Combine(repo.Root, ".git", "hooks", "commit-msg");
        await File.WriteAllTextAsync(hook, $"#!/bin/sh\necho '{Credit}' >> \"$1\"\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        var result = await Git.PublishAsync(repo.Root, [Commit, Empty, "-m", "fix: ordinary message"], CancellationToken.None);
        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(File.Exists(hook)).IsTrue();
        await Assert.That((await Git.RunAsync(repo.Root, ["config", "--local", "--get", "core.hooksPath"], CancellationToken.None)).IsSuccess).IsFalse();
    }
}
