// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text.Json;

namespace AgentGrid.App.Services.Repositories;

/// <summary>Discovers repositories through existing CLI accounts and clones validated HTTPS sources.</summary>
internal static partial class RepositoryCatalog
{
    /// <summary>The GitHub provider name.</summary>
    private const string GitHub = "GitHub";

    /// <summary>The GitHub host.</summary>
    private const string GitHubHost = "github.com";

    /// <summary>The host argument.</summary>
    private const string HostArgument = "--hostname";

    /// <summary>The repository page size.</summary>
    private const int PageSize = 100;

    /// <summary>The Azure repository path length.</summary>
    private const int AzureSegments = 4;

    /// <summary>The Git suffix length.</summary>
    private const int GitSuffixLength = 4;

    /// <summary>The request deadline in seconds.</summary>
    private const int RequestSeconds = 60;

    /// <summary>The Azure DevOps resource identifier.</summary>
    private const string AzureResource = "499b84ac-1321-427f-aa17-267ca6975798";

    /// <summary>Lists every accessible page, optionally filtering names or selecting a direct repository URL.</summary>
    /// <param name="provider">GitHub or Azure DevOps.</param>
    /// <param name="organization">The Azure organization or optional GitHub owner.</param>
    /// <param name="query">A name filter or HTTPS repository URL.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>Repositories bound to the current signed-in account.</returns>
    /// <exception cref="InvalidOperationException">The selection or provider response is invalid.</exception>
    internal static async Task<IReadOnlyList<HostedRepository>> ListAsync(string provider, string organization, string query, CancellationToken token)
    {
        organization = provider == GitHub ? organization.Trim() : AzureOrganization(organization);
        var account = await AccountAsync(provider, token).ConfigureAwait(false);
        if (Uri.TryCreate(query.Trim(), UriKind.Absolute, out var direct))
        {
            var selected = ParseUrl(provider, direct, account);
            if (organization.Length != 0 && !string.Equals(selected.Organization, organization.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The repository belongs to a different organization.");
            }

            await ValidateAsync(selected, token).ConfigureAwait(false);
            return [selected];
        }

        var results = provider == GitHub
            ? await GitHubAsync(organization.Trim(), account, token).ConfigureAwait(false)
            : await AzureAsync(organization.Trim(), account, token).ConfigureAwait(false);
        var filter = query.Trim();
        _ = results.RemoveAll(item => !item.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) && !item.Project.Contains(filter, StringComparison.OrdinalIgnoreCase));
        results.Sort(static (left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Url.AbsoluteUri, right.Url.AbsoluteUri));
        return results;
    }

    /// <summary>Clones a revalidated selection into a new child of an existing parent.</summary>
    /// <param name="repository">The selected repository and account binding.</param>
    /// <param name="parent">The chosen existing parent folder.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The completed local repository path and any staging cleanup warning.</returns>
    /// <exception cref="InvalidOperationException">The selection or provider response is invalid.</exception>
    internal static async Task<(string Folder, string Warning)> CloneAsync(HostedRepository repository, string parent, CancellationToken token)
    {
        var parsed = ParseUrl(repository.Provider, repository.Url, repository.Account);
        if (parsed != repository)
        {
            throw new InvalidOperationException("The repository selection is invalid. Refresh the repository list.");
        }

        await ValidateAsync(repository, token).ConfigureAwait(false);
        var root = Path.GetFullPath(parent);
        if (!Directory.Exists(root) || (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException("Choose an existing local parent folder.");
        }

        var name = repository.Name;
        if (InvalidLocalName(name))
        {
            throw new InvalidOperationException("The repository name cannot be used as a local folder.");
        }

        var destination = Path.Combine(root, name);
        if (Directory.Exists(destination) || File.Exists(destination))
        {
            throw new InvalidOperationException("The destination already exists. Choose another parent folder.");
        }

        var secret = repository.Provider == GitHub
            ? (await RunAsync(
                "gh",
                ["auth", "token", HostArgument, GitHubHost],
                token).ConfigureAwait(false)).Trim()
            : await AzureTokenAsync(token).ConfigureAwait(false);
        var staging = Path.Combine(root, $".agentgrid-clone-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(staging);
        var committed = false;
        string warning;
        try
        {
            var checkout = Path.Combine(staging, "repository");
            var environment = CloneEnvironment(repository, secret, staging);
            await RequireAccountAsync(repository, token).ConfigureAwait(false);
            _ = await RunAsync(
                "git",
                ["-c", "http.followRedirects=false", "-c", "protocol.allow=never", "-c", "protocol.https.allow=always",
                    "clone", "--template=", "--", repository.Url.AbsoluteUri, checkout],
                token,
                environment).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            Directory.Move(checkout, destination);
            committed = true;
        }
        finally
        {
            warning = RemoveStaging(staging, committed);
        }

        return (destination, warning);
    }

    /// <summary>Parses only supported credential-free canonical HTTPS repository addresses.</summary>
    /// <param name="provider">The selected provider.</param>
    /// <param name="url">The supplied address.</param>
    /// <param name="account">The signed-in account.</param>
    /// <returns>A canonical repository selection.</returns>
    /// <exception cref="ArgumentException">The provider or repository address is invalid.</exception>
    internal static HostedRepository ParseUrl(string provider, Uri url, string account)
    {
        if (InvalidAddress(url))
        {
            throw new ArgumentException("Use a credential-free HTTPS repository URL.", nameof(url));
        }

        url = CanonicalAzureUrl(url);
        var parts = url.AbsolutePath.Trim('/').Split('/');
        for (var index = 0; index < parts.Length; index++)
        {
            parts[index] = Uri.UnescapeDataString(parts[index]);
        }

        if (Array.Exists(parts, InvalidSegment))
        {
            throw new ArgumentException("The repository URL contains an invalid path.", nameof(url));
        }

        if (IsGitHub(provider, url, parts))
        {
            var name = parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? parts[1][..^GitSuffixLength] : parts[1];
            if (InvalidSegment(name))
            {
                throw new ArgumentException("The repository name is invalid.", nameof(url));
            }

            return new(provider, parts[0], string.Empty, name, account, new($"https://github.com/{Uri.EscapeDataString(parts[0])}/{Uri.EscapeDataString(name)}"));
        }

        if (IsAzure(provider, url, parts))
        {
            return new(
                provider,
                parts[0],
                parts[1],
                parts[3],
                account,
                new($"https://dev.azure.com/{Uri.EscapeDataString(parts[0])}/{Uri.EscapeDataString(parts[1])}/_git/{Uri.EscapeDataString(parts[3])}"));
        }

        throw new ArgumentException("Use a github.com owner/repository or dev.azure.com organization/project/_git/repository URL.", nameof(url));
    }

    /// <summary>Reads the active signed-in account without accepting token overrides.</summary>
    /// <param name="provider">The provider.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The account identifier.</returns>
    /// <exception cref="InvalidOperationException">The selection or provider response is invalid.</exception>
    /// <exception cref="ArgumentException">The provider or repository address is invalid.</exception>
    private static async Task<string> AccountAsync(string provider, CancellationToken token)
    {
        var account = provider switch
        {
            GitHub => await RunAsync(
                "gh",
                ["api", HostArgument, GitHubHost, "user", "--jq", ".login"],
                token).ConfigureAwait(false),
            "Azure DevOps" => await RunAzAsync(
            ["account", "show", "--query", "user.name", "--output", "tsv", "--only-show-errors"],
                token).ConfigureAwait(false),
            _ => throw new ArgumentException("Select a supported repository provider.", nameof(provider)),
        };
        return account.Trim().Length > 0 ? account.Trim() : throw new InvalidOperationException("Sign in to the provider CLI first.");
    }

    /// <summary>Rejects a changed active account.</summary>
    /// <param name="repository">The bound selection.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The validation task.</returns>
    /// <exception cref="InvalidOperationException">The selection or provider response is invalid.</exception>
    private static async Task RequireAccountAsync(HostedRepository repository, CancellationToken token)
    {
        if (!string.Equals(repository.Account, await AccountAsync(repository.Provider, token).ConfigureAwait(false), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The signed-in account changed. Refresh the repository list.");
        }
    }

    /// <summary>Rechecks access using the selected provider and account.</summary>
    /// <param name="repository">The selection.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The validation task.</returns>
    private static async Task ValidateAsync(HostedRepository repository, CancellationToken token)
    {
        await RequireAccountAsync(repository, token).ConfigureAwait(false);
        if (repository.Provider == GitHub)
        {
            _ = await RunAsync(
                "gh",
                ["api", HostArgument, GitHubHost, $"repos/{Uri.EscapeDataString(repository.Organization)}/{Uri.EscapeDataString(repository.Name)}"],
                token).ConfigureAwait(false);
        }
        else
        {
            using var client = await AzureClientAsync(token).ConfigureAwait(false);
            using var response = await client.GetAsync(
                new Uri($"{AzureBase(repository.Organization)}{Uri.EscapeDataString(repository.Project)}/_apis/git/repositories/{Uri.EscapeDataString(repository.Name)}?api-version=7.1"),
                token).ConfigureAwait(false);
            _ = response.EnsureSuccessStatusCode();
        }
    }

    /// <summary>Reads all GitHub repository pages visible to the authenticated account.</summary>
    /// <param name="owner">An optional owner filter.</param>
    /// <param name="account">The account binding.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>Accessible repositories.</returns>
    private static async Task<List<HostedRepository>> GitHubAsync(string owner, string account, CancellationToken token)
    {
        var results = new List<HostedRepository>();
        for (var page = 1; true; page++)
        {
            using var document = JsonDocument.Parse(await RunAsync(
                "gh",
                ["api", HostArgument, GitHubHost, $"user/repos?affiliation=owner,collaborator,organization_member&per_page=100&page={page.ToString(CultureInfo.InvariantCulture)}"],
                token).ConfigureAwait(false));
            foreach (var item in document.RootElement.EnumerateArray())
            {
                var repository = ParseUrl(GitHub, new(item.GetProperty("html_url").GetString()!), account);
                if (owner.Length == 0 || repository.Organization.Equals(owner, StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(repository);
                }
            }

            if (document.RootElement.GetArrayLength() < PageSize)
            {
                return results;
            }
        }
    }

    /// <summary>Reads Azure projects with continuation tokens and every project's repositories.</summary>
    /// <param name="organization">The explicit organization.</param>
    /// <param name="account">The account binding.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>Accessible repositories.</returns>
    /// <exception cref="InvalidOperationException">The selection or provider response is invalid.</exception>
    private static async Task<List<HostedRepository>> AzureAsync(string organization, string account, CancellationToken token)
    {
        var root = AzureBase(organization);
        using var client = await AzureClientAsync(token).ConfigureAwait(false);
        var results = new List<HostedRepository>();
        string? continuation = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        do
        {
            using var response = await client.GetAsync(
                new Uri($"{root}_apis/projects?api-version=7.1&$top=100{ContinuationQuery(continuation)}"),
                token).ConfigureAwait(false);
            _ = response.EnsureSuccessStatusCode();
            using var projects = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            foreach (var project in projects.RootElement.GetProperty("value").EnumerateArray())
            {
                var projectName = project.GetProperty("name").GetString()!;
                using var repositories = await client.GetAsync(
                    new Uri($"{root}{Uri.EscapeDataString(projectName)}/_apis/git/repositories?api-version=7.1"),
                    token).ConfigureAwait(false);
                if (repositories.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.NotFound)
                {
                    continue;
                }

                _ = repositories.EnsureSuccessStatusCode();
                using var items = JsonDocument.Parse(await repositories.Content.ReadAsStringAsync(token).ConfigureAwait(false));
                foreach (var item in items.RootElement.GetProperty("value").EnumerateArray())
                {
                    var repositoryName = item.GetProperty("name").GetString()!;
                    results.Add(ParseUrl("Azure DevOps", new($"{root}{Uri.EscapeDataString(projectName)}/_git/{Uri.EscapeDataString(repositoryName)}"), account));
                }
            }

            continuation = response.Headers.TryGetValues("x-ms-continuationtoken", out var values) ? FirstValue(values) : null;
            if (continuation is not null && !seen.Add(continuation))
            {
                throw new InvalidOperationException("Azure DevOps returned a repeated page token.");
            }
        }
        while (!string.IsNullOrEmpty(continuation));
        return results;
    }

    /// <summary>Validates and builds an organization API root.</summary>
    /// <param name="organization">The organization name.</param>
    /// <returns>The HTTPS root.</returns>
    /// <exception cref="ArgumentException">The provider or repository address is invalid.</exception>
    private static string AzureBase(string organization)
    {
        if (organization.Length == 0 || InvalidOrganization(organization))
        {
            throw new ArgumentException("Enter an Azure DevOps organization name.", nameof(organization));
        }

        return $"https://dev.azure.com/{organization}/";
    }

    /// <summary>Gets a short-lived Azure DevOps access token without persisting it.</summary>
    /// <param name="token">Cancellation.</param>
    /// <returns>The access token.</returns>
    private static async Task<string> AzureTokenAsync(CancellationToken token) => (await RunAzAsync(
            ["account", "get-access-token", "--resource", AzureResource, "--query", "accessToken", "--output", "tsv", "--only-show-errors"],
                token).ConfigureAwait(false)).Trim();

    /// <summary>Creates a redirect-disabled authenticated Azure client.</summary>
    /// <param name="token">Cancellation.</param>
    /// <returns>The caller-owned client.</returns>
    private static async Task<HttpClient> AzureClientAsync(CancellationToken token)
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, CheckCertificateRevocationList = true }) { Timeout = TimeSpan.FromSeconds(RequestSeconds) };
        client.DefaultRequestHeaders.Authorization = new("Bearer", await AzureTokenAsync(token).ConfigureAwait(false));
        client.DefaultRequestHeaders.Add("X-TFS-FedAuthRedirect", "Suppress");
        return client;
    }
}
