// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Browsing;
using AgentGrid.App.ViewModels;
using AgentGrid.Engine.Browser;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks provider redirect boundaries and the user-only capability boundary.</summary>
internal sealed class RepositoryBrowserTests
{
    /// <summary>The smallest supported test viewport.</summary>
    private const int ViewportSize = 240;

    /// <summary>Checks a public PR in a disposable, user-only profile when explicitly enabled.</summary>
    /// <returns>Verification of the page and capture.</returns>
    [Test]
    internal async Task OpensPublicPullRequest()
    {
        var executable = Environment.GetEnvironmentVariable("AGENTGRID_REPOSITORY_BROWSER");
        if (string.IsNullOrEmpty(executable))
        {
            Skip.Test("Set AGENTGRID_REPOSITORY_BROWSER to run the public GitHub page check.");
            return;
        }

        const int width = 1024;
        const int height = 720;
        const int timeoutSeconds = 60;
        using var folder = new TestFolder();
        var profiles = new BrowserProfiles(folder.Path);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        var token = timeout.Token;
        await using var browser = new BrowserSession { RepositoryBrowsing = true };
        await browser.StartAsync(executable, profiles.DirectoryFor(profiles.Create("Review")), token);
        var tab = await browser.OpenAsync(new("https://github.com/ChrisPulman/AgentGrid/pull/177"), width, height, token);
        await Assert.That(tab.Blocked).IsFalse();
        await Assert.That(tab.Title).Contains("AgentGrid");
        await Assert.That((await browser.CaptureAsync(tab, token)).Length).IsGreaterThan(0);
    }

    /// <summary>The engine refuses agent operations even when invoked directly.</summary>
    /// <returns>The user-only engine boundary check.</returns>
    [Test]
    internal async Task EngineRefusesAgentOperations()
    {
        await using var browser = new BrowserSession { RepositoryBrowsing = true };
        var tab = new BrowserTab("target", "session", new("https://github.com/"));
        var action = BrowserAction.Parse("[\"status\"]", tab, ViewportSize, ViewportSize);
        await Assert.That(() => browser.ExecuteAsync(tab, action, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Only HTTPS provider documents participate in interactive sign-in.</summary>
    /// <returns>The provider policy checks.</returns>
    [Test]
    internal async Task RestrictsProviderDestinations()
    {
        await Assert.That(RepositoryBrowserAddress.Permitted(new("https://github.com/owner/repo/pull/1"))).IsTrue();
        await Assert.That(RepositoryBrowserAddress.Permitted(new("https://dev.azure.com/org/project/_git/repo"))).IsTrue();
        await Assert.That(RepositoryBrowserAddress.Permitted(new("https://login.microsoftonline.com/common/oauth2/authorize"))).IsTrue();
        await Assert.That(RepositoryBrowserAddress.Permitted(new("https://org.visualstudio.com/"))).IsTrue();
        await Assert.That(RepositoryBrowserAddress.Permitted(new("https://github.com.attacker.test/"))).IsFalse();
        await Assert.That(RepositoryBrowserAddress.Permitted(new("https://visualstudio.com.attacker.test/"))).IsFalse();
        await Assert.That(RepositoryBrowserAddress.Permitted(new("https://github.com:8443/"))).IsFalse();
        await Assert.That(RepositoryBrowserAddress.Permitted(new("http://github.com/"))).IsFalse();
        await Assert.That(RepositoryBrowserAddress.Permitted(new("https://token@github.com/"))).IsFalse();
        await Assert.That(RepositoryBrowserAddress.Permitted(new("file:///private.txt"))).IsFalse();
    }

    /// <summary>A repository model never grants or publishes agent credentials.</summary>
    /// <returns>The capability checks.</returns>
    [Test]
    internal async Task RefusesAgentControl()
    {
        using var folder = new TestFolder();
        await using var model = new WorkspaceBrowserViewModel(folder.Path, userOnly: true);
        model.GrantControl();
        await Assert.That(model.UserOnly).IsTrue();
        await Assert.That(model.Controlled).IsFalse();
        await Assert.That(model.Credential).IsEmpty();
        await Assert.That(model.NodeNames).IsEmpty();
        await Assert.That(model.Status).Contains("Agent access is disabled");
        model.Address = "https://github.com/owner/repo";
        await model.NewTabAsync();
        await Assert.That(model.NeedsApproval).IsTrue();
        await Assert.That(model.Running).IsFalse();
    }
}
