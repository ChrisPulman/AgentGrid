// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Repositories;

namespace AgentGrid.Tests;

/// <summary>Checks canonical repository selection without authenticating to remote providers.</summary>
internal sealed class RepositoryCatalogTests
{
    /// <summary>The GitHub provider name.</summary>
    private const string GitHub = "GitHub";

    /// <summary>Normalizes GitHub clone URLs and binds the current account.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CanonicalGitHubSelection()
    {
        var item = RepositoryCatalog.ParseUrl(GitHub, new("https://github.com/example/private.git"), "signed-in-user");
        await Assert.That(item.Organization).IsEqualTo("example");
        await Assert.That(item.Name).IsEqualTo("private");
        await Assert.That(item.Project).IsEmpty();
        await Assert.That(item.Account).IsEqualTo("signed-in-user");
        await Assert.That(item.Url.AbsoluteUri).IsEqualTo("https://github.com/example/private");
    }

    /// <summary>Preserves Azure project and repository names with spaces.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CanonicalAzureSelection()
    {
        var item = RepositoryCatalog.ParseUrl("Azure DevOps", new("https://dev.azure.com/example/My%20Project/_git/My%20Repository"), "account@example.com");
        await Assert.That(item.Project).IsEqualTo("My Project");
        await Assert.That(item.Name).IsEqualTo("My Repository");
        await Assert.That(item.Url.AbsoluteUri).IsEqualTo("https://dev.azure.com/example/My%20Project/_git/My%20Repository");
    }

    /// <summary>Rejects credentials, alternate hosts, query strings, fragments, and ambiguous paths.</summary>
    /// <param name="provider">The selected provider.</param>
    /// <param name="url">The rejected address.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(GitHub, "http://github.com/example/repository")]
    [Arguments(GitHub, "https://secret@github.com/example/repository")]
    [Arguments(GitHub, "https://github.com.example.com/example/repository")]
    [Arguments(GitHub, "https://github.com/example/repository?secret=value")]
    [Arguments(GitHub, "https://github.com/example/repository#fragment")]
    [Arguments(GitHub, "https://github.com:444/example/repository")]
    [Arguments(GitHub, "https://github.com/example/repository/issues")]
    [Arguments(GitHub, "https://github.com/example/repository%2fother")]
    [Arguments("Azure DevOps", "https://example.visualstudio.com.invalid/project/_git/repository")]
    [Arguments("Azure DevOps", "https://dev.azure.com/example/project/_git/repository/extra")]
    internal async Task RejectsUnsafeSelection(string provider, string url) =>
        await Assert.That(() => RepositoryCatalog.ParseUrl(provider, new(url), "account")).Throws<ArgumentException>();

    /// <summary>Supports modern and legacy organization entry.</summary>
    /// <param name="input">Organization URL or name.</param>
    /// <returns>The normalized name assertion.</returns>
    [Test]
    [Arguments("example")]
    [Arguments("https://example.visualstudio.com/")]
    [Arguments("https://dev.azure.com/example")]
    internal async Task OrganizationFormats(string input) =>
        await Assert.That(RepositoryCatalog.AzureOrganization(input)).IsEqualTo("example");
}
