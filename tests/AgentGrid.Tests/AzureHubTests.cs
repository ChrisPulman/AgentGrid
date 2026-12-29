// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Repositories;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks Azure operation validation without invoking credentials or network services.</summary>
internal sealed class AzureHubTests
{
    /// <summary>Work items section.</summary>
    private const string Issues = "Issues";

    /// <summary>Shared deterministic responses. No external requests are possible.</summary>
    private static HttpClient _http = null!;

    /// <summary>Initializes the shared offline responses.</summary>
    [Before(HookType.Class)]
    public static void SetupHttp() => _http = new(new ChannelHandler(static _ => """{"id":"project-id","lastMergeSourceCommit":{"commitId":"current"}}"""));

    /// <summary>Disposes the shared offline transport after the last test.</summary>
    [After(HookType.Class)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void DisposeHttp() => _http.Dispose();

    /// <summary>Unsupported actions fail before starting authentication.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsUnsupportedActionsBeforeAuthentication()
    {
        var repository = Repository();
        await Assert.ThrowsAsync<ArgumentException>(
            () => AzureHub.ExecuteAsync(repository, Issues, new("Merge"), null, new(string.Empty, string.Empty, string.Empty), CancellationToken.None));
    }

    /// <summary>Mutations that require a selected record cannot proceed without one.</summary>
    /// <param name="section">The hub section.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(Issues)]
    [Arguments("Pull requests")]
    [Arguments("Actions")]
    [Arguments("Discussions")]
    [Arguments("Agents")]
    [Arguments("Wiki")]
    internal async Task RequiresSelectedItemBeforeAuthentication(string section)
    {
        var repository = Repository();
        var action = SelectAction(section, true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => AzureHub.ExecuteAsync(repository, section, action, null, new("title", "body", "state"), CancellationToken.None));
    }

    /// <summary>Creation requires its labeled title before starting authentication.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsMissingCreationTitleBeforeAuthentication()
    {
        var repository = Repository();
        var action = SelectAction(Issues, false);
        await Assert.ThrowsAsync<ArgumentException>(() => AzureHub.ExecuteAsync(repository, Issues, action, null, new(" ", "description", "Issue"), CancellationToken.None));
    }

    /// <summary>Verifies a merge uses the selected revision and keeps branch policy enabled.</summary>
    /// <returns>The offline command checks.</returns>
    [Test]
    internal async Task SimulatesProtectedMerge()
    {
        const string section = "Pull requests";
        var repository = Repository();
        var item = new HubItem("23", "Example", string.Empty, repository.Url, "current");
        var context = new AzureHub.Mutation(repository, new("Merge"), item, new(string.Empty, string.Empty, string.Empty), _http, CancellationToken.None);
        var request = await AzureHub.BuildAsync(context, section);
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Patch);
        await Assert.That(request.Url).Contains("/pullrequests/23?");
        await Assert.That(request.Body?["completionOptions"]?["bypassPolicy"]?.GetValue<bool>()).IsFalse();
        await Assert.That(request.Body?["lastMergeSourceCommit"]?["commitId"]?.ToString()).IsEqualTo(item.Revision);
        var stale = context with { Item = item with { Revision = "outdated" } };
        await Assert.ThrowsAsync<InvalidOperationException>(() => AzureHub.BuildAsync(stale, section));
    }

    /// <summary>Verifies project wiki creation resolves the target project first.</summary>
    /// <returns>The offline command checks.</returns>
    [Test]
    internal async Task SimulatesWikiCreation()
    {
        var context = new AzureHub.Mutation(Repository(), new("Create wiki"), null, new("Manual", string.Empty, string.Empty), _http, CancellationToken.None);
        var request = await AzureHub.BuildAsync(context, "Wiki");
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(request.Url).Contains("/_apis/wiki/wikis?");
        await Assert.That(request.Body?["projectId"]?.ToString()).IsEqualTo("project-id");
    }

    /// <summary>Creates a fixture without credentials or external calls.</summary>
    /// <returns>The fixture repository.</returns>
    private static HostedRepository Repository() => new("Azure DevOps", "organization", "project", "repository", "account", new Uri("https://dev.azure.com/organization/project/_git/repository"));

    /// <summary>Selects an operation with the desired item requirement.</summary>
    /// <param name="section">The hub section.</param>
    /// <param name="needsItem">The required item behavior.</param>
    /// <returns>The matching operation.</returns>
    /// <exception cref="InvalidOperationException">No matching operation exists.</exception>
    private static HubAction SelectAction(string section, bool needsItem)
    {
        foreach (var action in AzureHub.Actions(section))
        {
            if (action.NeedsItem == needsItem)
            {
                return action;
            }
        }

        throw new InvalidOperationException("The section has no matching action.");
    }
}
