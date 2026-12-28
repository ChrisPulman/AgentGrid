// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Publishes and checks out reviewed branches using disposable bare remotes.</summary>
internal sealed class ForgeBranchesTests
{
    /// <summary>The branch under review.</summary>
    private const string Topic = "review-topic";

    /// <summary>The default remote branch.</summary>
    private const string Main = "main";

    /// <summary>The revision inspection command.</summary>
    private const string Revision = "rev-parse";

    /// <summary>The branch checkout command.</summary>
    private const string Switch = "switch";

    /// <summary>The topic's commit subject.</summary>
    private const string Subject = "feat: add the reviewed change";

    /// <summary>Publication sends the reviewed source to one branch and preserves the base.</summary>
    /// <returns>The publication assertions.</returns>
    [Test]
    internal async Task PublishesReviewedCommitAndEditableDetails()
    {
        using var repo = await CreateAsync();
        var target = Target(repo);
        repo.Write(".git/info/exclude", "output.log\n");
        repo.Write("output.log", "local-only build output");
        var draft = await ForgeBranches.GenerateAsync(repo.Root, target, string.Empty, CancellationToken.None);
        await Assert.That(draft.Title).IsEqualTo(Subject);
        await Assert.That(draft.Target).IsEqualTo(Main);
        await Assert.That(draft.Body).Contains(Subject).And.Contains("## Checklist");
        var edited = draft with { Title = "feat: reviewed title", Body = "Reviewed description" };
        await ForgeBranches.PushAsync(repo.Root, target, edited, CancellationToken.None);
        await Assert.That(await repo.GitAsync($"--git-dir={repo.Remote}", Revision, $"refs/heads/{Topic}")).IsEqualTo(draft.Head);
        await Assert.That(await repo.GitAsync($"--git-dir={repo.Remote}", Revision, $"refs/heads/{Main}")).IsEqualTo(draft.Base);
    }

    /// <summary>A branch with a published parent can use that parent as the next stack base.</summary>
    /// <returns>The stacked preview assertions.</returns>
    [Test]
    internal async Task SupportsPublishedStackBase()
    {
        using var repo = await CreateAsync();
        var target = Target(repo);
        var first = await ForgeBranches.GenerateAsync(repo.Root, target, Main, CancellationToken.None);
        await ForgeBranches.PushAsync(repo.Root, target, first, CancellationToken.None);
        const string next = "review-next";
        _ = await repo.GitAsync(Switch, "-c", next);
        repo.Write("next.txt", "next\n");
        _ = await repo.CommitAsync("feat: next layer", "next.txt");
        var draft = await ForgeBranches.GenerateAsync(repo.Root, target, Topic, CancellationToken.None);
        await Assert.That(draft.Base).IsEqualTo(first.Head);
        await Assert.That(draft.Branch).IsEqualTo(next);
        await Assert.That(draft.Body).Contains("next layer").And.DoesNotContain(Subject);
    }

    /// <summary>Local or remote movement invalidates the approved publication endpoints.</summary>
    /// <param name="remote">Whether the target moves instead of the source.</param>
    /// <returns>The stale preview rejection.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task RejectsStalePublication(bool remote)
    {
        using var repo = await CreateAsync();
        var target = Target(repo);
        var draft = await ForgeBranches.GenerateAsync(repo.Root, target, Main, CancellationToken.None);
        if (remote)
        {
            _ = await repo.GitAsync("push", repo.Remote, $"{draft.Head}:refs/heads/{Main}");
        }
        else
        {
            _ = await repo.GitAsync("commit", "--allow-empty", "-m", "Another change");
        }

        await Assert.That(() => ForgeBranches.PushAsync(repo.Root, target, draft, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(await repo.GitAsync($"--git-dir={repo.Remote}", "for-each-ref", $"refs/heads/{Topic}")).IsEmpty();
    }

    /// <summary>Unsafe branch names and dirty checkout contents cannot be published.</summary>
    /// <param name="basis">The invalid base.</param>
    /// <returns>The rejection checks.</returns>
    [Test]
    [Arguments("--upload-pack=evil")]
    [Arguments("refs/heads/main")]
    [Arguments("missing")]
    internal async Task RejectsUnsafeOrMissingBase(string basis)
    {
        using var repo = await CreateAsync();
        await Assert.That(() => ForgeBranches.GenerateAsync(repo.Root, Target(repo), basis, CancellationToken.None)).Throws<InvalidOperationException>();
        repo.Write("untracked.txt", "keep this\n");
        await Assert.That(() => ForgeBranches.GenerateAsync(repo.Root, Target(repo), Main, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Custom routing and a changed origin cannot bypass the reviewed destination.</summary>
    /// <returns>The routing rejection.</returns>
    [Test]
    internal async Task RejectsChangedOriginAndCustomRouting()
    {
        using var repo = await CreateAsync();
        var target = Target(repo);
        var draft = await ForgeBranches.GenerateAsync(repo.Root, target, Main, CancellationToken.None);
        _ = await repo.GitAsync("config", "remote.origin.push", "refs/heads/main");
        await Assert.That(() => ForgeBranches.PushAsync(repo.Root, target, draft, CancellationToken.None)).Throws<InvalidOperationException>();
        _ = await repo.GitAsync("config", "--unset", "remote.origin.push");
        await Assert.That(() => ForgeBranches.PushAsync(repo.Root, target with { Url = "https://github.com/other/repo" }, draft, CancellationToken.None))
            .Throws<InvalidOperationException>();
    }

    /// <summary>Checkout never resets an existing local branch or overwrites local edits.</summary>
    /// <returns>The checkout checks.</returns>
    [Test]
    internal async Task ChecksOutPinnedBranchAndRejectsMovedLocal()
    {
        using var repo = await CreateAsync();
        var target = Target(repo);
        var draft = await ForgeBranches.GenerateAsync(repo.Root, target, Main, CancellationToken.None);
        await ForgeBranches.PushAsync(repo.Root, target, draft, CancellationToken.None);
        _ = await repo.GitAsync(Switch, Main);
        _ = await repo.GitAsync("branch", "-D", Topic);
        var change = new ForgeChange(1, draft.Title, Topic, Main, "https://github.com/example/repo/pull/1", draft.Head, false, false);
        await ForgeBranches.CheckoutAsync(repo.Root, target, change, CancellationToken.None);
        await Assert.That(await repo.GitAsync(Revision, "HEAD")).IsEqualTo(draft.Head);
        _ = await repo.GitAsync("commit", "--allow-empty", "-m", "local work");
        _ = await repo.GitAsync(Switch, Main);
        await Assert.That(() => ForgeBranches.CheckoutAsync(repo.Root, target, change, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(await repo.GitAsync("symbolic-ref", "--short", "HEAD")).IsEqualTo(Main);
        await Assert.That(() => ForgeBranches.CheckoutAsync(repo.Root, target, change with { Fork = true }, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(await repo.GitAsync("for-each-ref", "refs/agentgrid-forge")).IsEmpty();
    }

    /// <summary>Creates one topic commit above the pushed default branch.</summary>
    /// <returns>The temporary repository.</returns>
    private static async Task<TestRepository> CreateAsync()
    {
        var repo = await TestRepository.CreateAsync();
        _ = await repo.GitAsync(Switch, "-c", Topic);
        repo.Write(TestRepository.FileName, "reviewed change\n");
        _ = await repo.CommitAsync(Subject, TestRepository.FileName);
        return repo;
    }

    /// <summary>Supplies a local disposable destination to the branch transport.</summary>
    /// <param name="repo">The test checkout.</param>
    /// <returns>The isolated destination.</returns>
    private static ForgeTarget Target(TestRepository repo) => new(false, "github.com", "example/repo", "tester", repo.Remote);
}
