// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises explicit forge destinations and account identity without remote writes.</summary>
internal sealed class ForgeTransportTests
{
    /// <summary>The reviewed GitHub repository.</summary>
    private const string Address = "https://github.com/example/project.git";

    /// <summary>The selected CLI identity.</summary>
    private const string Login = "reviewer";

    /// <summary>The explicit API host selector.</summary>
    private const string HostOption = "--hostname";

    /// <summary>The api command value.</summary>
    private const string Api = "api";

    /// <summary>The user command value.</summary>
    private const string User = "user";

    /// <summary>The remote command value.</summary>
    private const string Remote = "remote";

    /// <summary>The set-url command value.</summary>
    private const string SetUrl = "set-url";

    /// <summary>The origin command value.</summary>
    private const string Origin = "origin";

    /// <summary>Reads HTTPS, SSH and nested GitLab groups.</summary>
    /// <param name="address">The origin URL.</param>
    /// <param name="repository">Expected path.</param>
    /// <param name="gitlab">Expected forge.</param>
    /// <returns>The parsing checks.</returns>
    [Test]
    [Arguments(Address, "example/project", false)]
    [Arguments("git@github.com:example/project.git", "example/project", false)]
    [Arguments("ssh://git@gitlab.com/team/sub/project.git", "team/sub/project", true)]
    [Arguments("https://gitlab.com/team/sub/project", "team/sub/project", true)]
    internal async Task ReadsExplicitRepository(string address, string repository, bool gitlab)
    {
        var target = ForgeTransport.Parse(address);
        await Assert.That(target.Repository).IsEqualTo(repository);
        await Assert.That(target.GitLab).IsEqualTo(gitlab);
        await Assert.That(target.Url).IsEqualTo(address);
        await Assert.That(target.Account).IsEmpty();
    }

    /// <summary>Rejects secret-bearing, redirected and malformed remotes.</summary>
    /// <param name="address">The unsafe origin.</param>
    /// <returns>The refusal checks.</returns>
    [Test]
    [Arguments("https://token@github.com/example/project.git")]
    [Arguments("https://github.com.evil.example/example/project.git")]
    [Arguments("https://github.com/example/project.git?token=secret")]
    [Arguments("https://github.com/example/project.git#fragment")]
    [Arguments("http://github.com/example/project.git")]
    [Arguments("https://github.com/example/group/project.git")]
    [Arguments("https://gitlab.com/team/%2e%2e/project.git")]
    [Arguments("https://gitlab.com/team/../project.git")]
    [Arguments("https://gitlab.com/team/./project.git")]
    [Arguments("git@github.com:example//project.git")]
    [Arguments("git@github.com:example:project.git")]
    [Arguments("https://github.com:8443/example/project.git")]
    [Arguments("ssh://other@github.com/example/project.git")]
    internal async Task RefusesAmbiguousAddress(string address) =>
        await Assert.That(() => ForgeTransport.Parse(address)).Throws<InvalidOperationException>();

    /// <summary>Uses the account returned by the explicit host, including GitLab usernames.</summary>
    /// <param name="gitlab">Whether to use GitLab.</param>
    /// <returns>The resolver checks.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task ResolvesActiveAccount(bool gitlab)
    {
        using var repo = await TestRepository.CreateAsync();
        var address = gitlab ? "git@gitlab.com:team/sub/project.git" : Address;
        _ = await repo.GitAsync(Remote, SetUrl, Origin, address);
        var called = false;
        var target = await ForgeTransport.ResolveAsync(repo.Root, CancellationToken.None, async (forge, arguments, _) =>
        {
            called = true;
            await Assert.That(arguments).IsEquivalentTo(new[] { Api, HostOption, forge.Host, User });
            return gitlab ? "{\"username\":\"reviewer\"}" : "{\"login\":\"reviewer\"}";
        });
        await Assert.That(called).IsTrue();
        await Assert.That(target.Account).IsEqualTo(Login);
        await Assert.That(target.GitLab).IsEqualTo(gitlab);
    }

    /// <summary>Refuses different push destinations before asking the CLI to authenticate.</summary>
    /// <returns>The resolver failure checks.</returns>
    [Test]
    internal async Task RejectsCustomPushDestination()
    {
        using var repo = await TestRepository.CreateAsync();
        _ = await repo.GitAsync(Remote, SetUrl, Origin, Address);
        _ = await repo.GitAsync(Remote, SetUrl, "--push", Origin, "https://github.com/other/project.git");
        var called = false;
        await Assert.That(() => ForgeTransport.ResolveAsync(repo.Root, CancellationToken.None, (_, _, _) =>
        {
            called = true;
            return Task.FromResult("{}");
        })).Throws<InvalidOperationException>();
        await Assert.That(called).IsFalse();
    }

    /// <summary>Account switches and unavailable identity responses invalidate a review.</summary>
    /// <param name="response">The live account response.</param>
    /// <returns>The account refusal.</returns>
    [Test]
    [Arguments("{\"login\":\"other\"}")]
    [Arguments("{}")]
    [Arguments("not json")]
    [Arguments("{\"login\":null}")]
    internal async Task RejectsChangedIdentity(string response)
    {
        var target = ForgeTransport.Parse(Address) with { Account = Login };
        await Assert.That(() => ForgeTransport.RequireAccount(target, response)).Throws<InvalidOperationException>();
    }

    /// <summary>API processes carry explicit arguments and avoid checkout inference.</summary>
    /// <returns>The launch checks.</returns>
    [Test]
    internal async Task PinsProcessHost()
    {
        var target = ForgeTransport.Parse(Address) with { Account = Login };
        var arguments = new[] { Api, HostOption, target.Host, User };
        var start = ForgeTransport.CreateStart(target, arguments);
        await Assert.That(start.FileName).IsEqualTo("gh");
        await Assert.That(start.WorkingDirectory).IsEqualTo(Path.GetTempPath());
        await Assert.That(start.UseShellExecute).IsFalse();
        await Assert.That(start.Environment.ContainsKey("GH_REPO")).IsFalse();
        await Assert.That(start.Environment["GH_HOST"]).IsEqualTo(target.Host);
        await Assert.That(start.ArgumentList).IsEquivalentTo(arguments);
        await Assert.That(() => ForgeTransport.CreateStart(target, [Api, HostOption, target.Host, HostOption, "other.example", User]))
            .Throws<InvalidOperationException>();
    }
}
