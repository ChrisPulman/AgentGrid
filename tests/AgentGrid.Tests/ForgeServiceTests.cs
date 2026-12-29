// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks the node boundary between inspecting a change and writing to the forge.</summary>
internal sealed class ForgeServiceTests
{
    /// <summary>Git or provider argument for rev-parse.</summary>
    private const string Revision = "rev-parse";

    /// <summary>One repository on a test account.</summary>
    private static readonly ForgeTarget _target = new(false, "github.com", "user/project", "maintainer", "https://github.com/user/project.git");

    /// <summary>The preview to confirm.</summary>
    private static readonly ForgeReview _preview = new(
        new(1, "Fix", "topic", "main", "https://github.com/user/project/pull/1", new string('a', 40), false, false),
        new string('b', 40),
        string.Empty,
        [new("build", "SUCCESS", "Built", string.Empty, false, false)]);

    /// <summary>Rechecks every bound part and rejects a stale or blocked decision.</summary>
    /// <param name="mutation">Which part of the review changes.</param>
    /// <returns>The write assertions.</returns>
    [Test]
    [Arguments("account")]
    [Arguments("head")]
    [Arguments("base")]
    [Arguments("gate")]
    [Arguments("signal")]
    [Arguments("blocked")]
    [Arguments("draft")]
    [Arguments("fork")]
    [Arguments("passed")]
    internal async Task VerifiesReviewBeforeWriting(string mutation)
    {
        var previous = mutation switch
        {
            "blocked" => _preview with { Gate = "Branch protection" },
            "draft" => _preview with { Change = _preview.Change with { Draft = true } },
            "fork" => _preview with { Change = _preview.Change with { Fork = true } },
            _ => _preview,
        };
        var current = mutation switch
        {
            "head" => previous with { Change = previous.Change with { Head = previous.Base } },
            "base" => previous with { Base = previous.Change.Head },
            "gate" => previous with { Gate = "Approval needed" },
            "signal" => previous with { Signals = [previous.Signals[0] with { Detail = "Changed" }] },
            _ => previous with { Signals = [.. previous.Signals] },
        };
        using var repo = mutation == "passed" ? await TestRepository.CreateAsync() : null;
        if (repo is not null)
        {
            var basis = await repo.GitAsync(Revision, "HEAD");
            _ = await repo.GitAsync("commit", "--allow-empty", "-m", "fix: verify source history");
            var head = await repo.GitAsync(Revision, "HEAD");
            current = current with { Base = basis, Change = current.Change with { Head = head } };
            previous = current;
        }

        var account = mutation == "account" ? _target with { Account = "other" } : _target;
        var client = new Adapter(current);
        var service = new ForgeService((_, _) => Task.FromResult(account), _ => client);
        var command = new ProjectCommand(ProjectAction.ForgeMerge, string.Empty) { Forge = _target, Inspection = previous, Target = "squash" };
        if (mutation == "passed")
        {
            var answer = await service.RunAsync(repo!.Root, command, CancellationToken.None);
            await Assert.That(answer.Text).Contains("Merged");
            await Assert.That(client.Merged).IsEqualTo(current);
            return;
        }

        await Assert.That(() => service.RunAsync(string.Empty, command, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(client.Merged).IsNull();
    }

    /// <summary>Publishes to a real local bare repository and checks the post-push account boundary.</summary>
    /// <param name="changeAccount">Whether the account switches between the push and the API operation.</param>
    /// <returns>The request and branch assertions.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task PublishesOnlyUnderTheReviewedAccount(bool changeAccount)
    {
        using var repo = await TestRepository.CreateAsync();
        _ = await repo.GitAsync("switch", "-c", "proposal");
        _ = await repo.GitAsync("commit", "--allow-empty", "-m", "feat: add support");
        var target = _target with { Url = repo.Remote };
        var client = new Adapter(_preview);
        var current = target;
        var service = new ForgeService(
            (_, _) =>
            {
                var result = current;
                if (changeAccount && client.Armed)
                {
                    current = target with { Account = "replacement" };
                }

                return Task.FromResult(result);
            },
            _ => client);
        var list = await service.RunAsync(repo.Root, new(ProjectAction.ForgeList, repo.Root), CancellationToken.None);
        var generate = new ProjectCommand(ProjectAction.ForgeGenerate, repo.Root) { Forge = list.Forge };
        var preview = await service.RunAsync(repo.Root, generate, CancellationToken.None);
        var edited = preview.Publication! with { Title = "feat: support reviewed change", Body = "Edited checklist" };
        var command = new ProjectCommand(ProjectAction.ForgePublish, repo.Root) { Forge = target, Publication = edited };
        client.Armed = true;
        if (changeAccount)
        {
            await Assert.That(() => service.RunAsync(repo.Root, command, CancellationToken.None)).Throws<InvalidOperationException>().WithMessageContaining("branch was pushed");
            await Assert.That(client.Published).IsNull();
        }
        else
        {
            var answer = await service.RunAsync(repo.Root, command, CancellationToken.None);
            await Assert.That(answer.Text).IsEqualTo(_preview.Change.Url);
            await Assert.That(client.Published).IsEqualTo(edited.Body);
        }

        var published = await repo.GitAsync($"--git-dir={repo.Remote}", Revision, "refs/heads/proposal");
        await Assert.That(published).IsEqualTo(edited.Head);
    }

    /// <summary>Even if asked directly, a restricted node cannot write.</summary>
    /// <returns>The permission checks.</returns>
    [Test]
    internal async Task NodeRefusesWrites()
    {
        var service = new ProjectService(Path.GetTempPath, isBusy: static () => true);
        foreach (var action in new[] { ProjectAction.ForgePublish, ProjectAction.ForgeMerge, ProjectAction.ForgeCheckout })
        {
            var command = new ProjectCommand(action, string.Empty);
            var readOnly = await service.RunAsync(command, PermissionLevel.ReadOnly, CancellationToken.None);
            await Assert.That(readOnly.Problem).Contains("read only");
            var busy = await service.RunAsync(command, PermissionLevel.AutoEdit, CancellationToken.None);
            await Assert.That(busy.Problem).Contains("running work");
        }
    }

    /// <summary>Records only an actual merge dispatch.</summary>
    /// <param name="review">Server snapshot.</param>
    private sealed class Adapter(ForgeReview review) : IForgeAdapter
    {
        /// <summary>Gets or sets whether to change account on the next inspection.</summary>
        internal bool Armed { get; set; }

        /// <summary>Gets the accepted publication.</summary>
        internal string? Published { get; private set; }

        /// <summary>Gets the accepted server state.</summary>
        internal ForgeReview? Merged { get; private set; }

        /// <inheritdoc/>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public Task<ForgeChange[]> ListAsync(ForgeTarget target, CancellationToken token) => Task.FromResult<ForgeChange[]>([review.Change]);

        /// <inheritdoc/>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public Task<ForgeReview> ReadAsync(ForgeTarget target, int number, CancellationToken token) => Task.FromResult(review);

        /// <inheritdoc/>
        public Task<string> PublishAsync(ForgeTarget target, string branch, string head, string basis, string title, string body, CancellationToken token)
        {
            Published = body;
            return Task.FromResult(review.Change.Url);
        }

        /// <inheritdoc/>
        public Task MergeAsync(ForgeTarget target, ForgeReview review, string method, CancellationToken token)
        {
            Merged = review;
            return Task.CompletedTask;
        }
    }
}
