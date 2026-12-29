// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks human commit identities without contacting a forge.</summary>
internal sealed class GitAccountTests
{
    /// <summary>Human names may contain ordinary names also used by model providers.</summary>
    /// <returns>The human identity check.</returns>
    [Test]
    internal async Task AcceptsHumanWithProviderGivenName()
    {
        var account = GitAccount.Validate(new("Claude Smith", "claude.smith@example.com"));
        await Assert.That(account.Name).IsEqualTo("Claude Smith");
    }

    /// <summary>Local filesystem repositories use explicitly configured humans.</summary>
    /// <returns>The identity checks.</returns>
    [Test]
    internal async Task ReadsExplicitLocalIdentity()
    {
        using var repo = await TestRepository.CreateAsync();
        var account = await GitAccount.ResolveAsync(repo.Root, CancellationToken.None);
        await Assert.That(account.Name).IsEqualTo("Tester");
        await Assert.That(account.Email).IsEqualTo("tester@localhost");
    }

    /// <summary>GitHub identities derive their private address from canonical API fields.</summary>
    /// <returns>The canonical address checks.</returns>
    [Test]
    internal async Task ReadsCanonicalGitHubIdentity()
    {
        using var repo = await TestRepository.CreateAsync();
        _ = await repo.GitAsync("remote", "set-url", "origin", "https://github.com/example/project.git");
        var account = await ForgeTransport.ResolveAccountAsync(repo.Root, CancellationToken.None, static (_, _, _) =>
            Task.FromResult("{\"login\":\"reviewer\",\"id\":123,\"email\":\"untrusted@example.com\"}"));
        await Assert.That(account.Name).IsEqualTo("reviewer");
        await Assert.That(account.Email).IsEqualTo("123+reviewer@users.noreply.github.com");
    }

    /// <summary>GitLab uses its authenticated user's configured commit email.</summary>
    /// <returns>The commit email check.</returns>
    [Test]
    internal async Task ReadsGitLabCommitEmail()
    {
        var target = ForgeTransport.Parse("https://gitlab.com/example/project.git");
        var account = ForgeTransport.ReadPublicationAccount(target, "{\"username\":\"reviewer\",\"commit_email\":\"reviewer@example.com\"}");
        await Assert.That(account.Email).IsEqualTo("reviewer@example.com");
    }

    /// <summary>Missing IDs, automation accounts and malformed identities fail closed.</summary>
    /// <param name="json">The untrusted account response.</param>
    /// <returns>The refusal check.</returns>
    [Test]
    [Arguments("{\"login\":\"reviewer\"}")]
    [Arguments("{\"login\":\"reviewer\",\"id\":0}")]
    [Arguments("{\"login\":\"reviewer\",\"id\":123,\"type\":\"Bot\"}")]
    [Arguments("{\"login\":\"dependabot\",\"id\":123}")]
    [Arguments("{\"login\":\"reviewer\\nInjected\",\"id\":123}")]
    internal async Task RejectsUnsafeForgeIdentity(string json) =>
        await Assert.That(() => ForgeTransport.ReadPublicationAccount(ForgeTransport.Parse("https://github.com/example/project.git"), json))
            .Throws<InvalidOperationException>();

    /// <summary>Provider identities and injected headers cannot be configured as humans.</summary>
    /// <param name="name">The proposed name.</param>
    /// <param name="email">The proposed email.</param>
    /// <returns>The refusal check.</returns>
    [Test]
    [Arguments("AgentGrid", "agentgrid@localhost")]
    [Arguments("Human", "noreply@anthropic.com")]
    [Arguments("Human\nInjected", "human@example.com")]
    [Arguments("Human", "Human <human@example.com>")]
    internal async Task RejectsUnsafeLocalIdentity(string name, string email) =>
        await Assert.That(() => GitAccount.Validate(new(name, email))).Throws<InvalidOperationException>();

    /// <summary>Unsupported network hosts cannot fall back to local Git configuration.</summary>
    /// <returns>The refusal check.</returns>
    [Test]
    internal async Task RejectsUnsupportedNetworkRemote()
    {
        using var repo = await TestRepository.CreateAsync();
        _ = await repo.GitAsync("remote", "set-url", "origin", "https://other.example/team/project.git");
        await Assert.That(() => GitAccount.ResolveAsync(repo.Root, CancellationToken.None)).Throws<InvalidOperationException>();
    }
}
