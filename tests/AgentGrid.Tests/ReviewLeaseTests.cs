// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises guarded rewritten-history pushes against disposable local bare remotes only.</summary>
internal sealed class ReviewLeaseTests
{
    /// <summary>The Topic Git argument.</summary>
    private const string Topic = "review-topic";

    /// <summary>The Main Git argument.</summary>
    private const string Main = "main";

    /// <summary>The Config Git argument.</summary>
    private const string Config = "config";

    /// <summary>The Checkout Git argument.</summary>
    private const string Checkout = "checkout";

    /// <summary>The Commit Git argument.</summary>
    private const string Commit = "commit";

    /// <summary>The AllowEmpty Git argument.</summary>
    private const string AllowEmpty = "--allow-empty";

    /// <summary>The Message Git argument.</summary>
    private const string Message = "-m";

    /// <summary>The Origin Git argument.</summary>
    private const string Origin = "origin";

    /// <summary>The TopicRef Git argument.</summary>
    private const string TopicRef = "refs/heads/review-topic";

    /// <summary>The TrackingRef Git argument.</summary>
    private const string TrackingRef = "refs/remotes/origin/review-topic";

    /// <summary>The UpdateRef Git argument.</summary>
    private const string UpdateRef = "update-ref";

    /// <summary>The PushUrl Git argument.</summary>
    private const string PushUrl = "remote.origin.pushurl";

    /// <summary>The revision inspection command.</summary>
    private const string Revision = "rev-parse";

    /// <summary>A reviewed rewrite updates exactly its branch and cannot be replayed.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReviewedRewriteUsesExactLease()
    {
        using var repository = await CreateAsync();
        var main = await repository.GitAsync(Revision, Main);
        var preview = await ReviewLeases.PreviewAsync(repository.Root, CancellationToken.None);
        await Assert.That(preview.Branch).IsEqualTo(Topic);
        await Assert.That(preview.LocalHead).IsNotEqualTo(preview.RemoteHead);
        await Assert.That(preview.Destination).DoesNotContain(repository.Remote);
        await Assert.That(preview.Summary).Contains("Remote-only");
        await ReviewLeases.PushAsync(repository.Root, preview, CancellationToken.None);
        await Assert.That(await repository.GitAsync($"--git-dir={repository.Remote}", Revision, TopicRef)).IsEqualTo(preview.LocalHead);
        await Assert.That(await repository.GitAsync($"--git-dir={repository.Remote}", Revision, "refs/heads/main")).IsEqualTo(main);
        await Assert.That(async () => await ReviewLeases.PushAsync(repository.Root, preview, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>A competing remote commit survives even if local tracking is subsequently refreshed.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CompetitorCannotBeOverwritten()
    {
        using var repository = await CreateAsync();
        var preview = await ReviewLeases.PreviewAsync(repository.Root, CancellationToken.None);
        var competitor = await repository.GitAsync(Revision, Main);
        await repository.GitAsync($"--git-dir={repository.Remote}", UpdateRef, TopicRef, competitor);
        await repository.GitAsync("fetch", Origin);
        await Assert.That(async () => await ReviewLeases.PushAsync(repository.Root, preview, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(await repository.GitAsync($"--git-dir={repository.Remote}", Revision, TopicRef)).IsEqualTo(competitor);
    }

    /// <summary>A changed local commit invalidates the review.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ChangedLocalHeadRequiresReview()
    {
        using var repository = await CreateAsync();
        var preview = await ReviewLeases.PreviewAsync(repository.Root, CancellationToken.None);
        await repository.GitAsync(Commit, AllowEmpty, Message, "After review");
        await Assert.That(async () => await ReviewLeases.PushAsync(repository.Root, preview, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>A record reconstructed from public display properties is not an issued approval.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CopiedReviewIsNotApproved()
    {
        using var repository = await CreateAsync();
        var preview = await ReviewLeases.PreviewAsync(repository.Root, CancellationToken.None);
        var copied = preview with { };
        await Assert.That(async () => await ReviewLeases.PushAsync(repository.Root, copied, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Unsafe routing and protected checkout states cannot produce an approval.</summary>
    /// <param name="guard">The unsafe condition.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(Main)]
    [Arguments("master")]
    [Arguments("default")]
    [Arguments("detached")]
    [Arguments("missing-tracking")]
    [Arguments("stale-tracking")]
    [Arguments("missing-remote")]
    [Arguments("other-upstream")]
    [Arguments("multiple-push")]
    [Arguments("different-push")]
    [Arguments("mirror")]
    [Arguments("push-refspec")]
    [Arguments("receive-pack")]
    internal async Task UnsafeStateCannotBeReviewed(string guard)
    {
        using var repository = await CreateAsync();
        switch (guard)
        {
            case Main:
            {
                await repository.GitAsync(Checkout, Main);
                break;
            }

            case "master":
            {
                await repository.GitAsync(Checkout, "-b", "master");
                break;
            }

            case "default":
            {
                await repository.GitAsync($"--git-dir={repository.Remote}", "symbolic-ref", "HEAD", TopicRef);
                break;
            }

            case "detached":
            {
                await repository.GitAsync(Checkout, "--detach");
                break;
            }

            case "missing-tracking":
            {
                await repository.GitAsync(UpdateRef, "-d", TrackingRef);
                break;
            }

            case "stale-tracking":
            {
                await repository.GitAsync(UpdateRef, TrackingRef, Main);
                break;
            }

            default:
            {
                await ConfigureUnsafeRoutingAsync(repository, guard);
                break;
            }
        }

        await Assert.That(async () => await ReviewLeases.PreviewAsync(repository.Root, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>A destination change after preview cannot redirect the approved push.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DestinationChangeInvalidatesReview()
    {
        using var repository = await CreateAsync();
        var preview = await ReviewLeases.PreviewAsync(repository.Root, CancellationToken.None);
        await repository.GitAsync(Config, PushUrl, $"{repository.Remote}.changed");
        await Assert.That(async () => await ReviewLeases.PushAsync(repository.Root, preview, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Sets one unsafe push routing condition on the disposable repository.</summary>
    /// <param name="repository">The local disposable fixture.</param>
    /// <param name="guard">The routing condition.</param>
    /// <returns>The completed configuration.</returns>
    private static async Task ConfigureUnsafeRoutingAsync(TestRepository repository, string guard)
    {
        switch (guard)
        {
            case "missing-remote":
            {
                await repository.GitAsync($"--git-dir={repository.Remote}", UpdateRef, "-d", TopicRef);
                break;
            }

            case "other-upstream":
            {
                await repository.GitAsync(Config, "branch.review-topic.merge", "refs/heads/main");
                break;
            }

            case "multiple-push":
            {
                await repository.GitAsync(Config, "--add", PushUrl, repository.Remote);
                await repository.GitAsync(Config, "--add", PushUrl, repository.Remote);
                break;
            }

            case "different-push":
            {
                await repository.GitAsync(Config, PushUrl, $"{repository.Remote}.other");
                break;
            }

            case "mirror":
            {
                await repository.GitAsync(Config, "remote.origin.mirror", "true");
                break;
            }

            case "push-refspec":
            {
                await repository.GitAsync(Config, "remote.origin.push", "refs/heads/*:refs/heads/*");
                break;
            }

            case "receive-pack":
            {
                await repository.GitAsync(Config, "remote.origin.receivepack", "custom-receive-pack");
                break;
            }
        }
    }

    /// <summary>Creates a disposable repository whose topic commit has been rewritten locally.</summary>
    /// <returns>The local test fixture.</returns>
    private static async Task<TestRepository> CreateAsync()
    {
        var repository = await TestRepository.CreateAsync();
        try
        {
            await repository.GitAsync(Checkout, "-b", Topic);
            await repository.GitAsync(Commit, AllowEmpty, Message, "Published topic");
            await repository.GitAsync("push", "--set-upstream", Origin, Topic);
            await repository.GitAsync(Commit, "--amend", AllowEmpty, Message, "Rewritten topic");
            return repository;
        }
        catch
        {
            repository.Dispose();
            throw;
        }
    }
}
