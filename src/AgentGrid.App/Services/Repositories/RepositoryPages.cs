// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Repositories;

/// <summary>Builds first-party web destinations independently of repository content.</summary>
internal static class RepositoryPages
{
    /// <summary>The canonical GitHub service.</summary>
    internal const string GitHub = "GitHub";

    /// <summary>The canonical Azure service.</summary>
    internal const string Azure = "Azure DevOps";

    /// <summary>Finds a supported web address for an existing checkout.</summary>
    /// <param name="remote">Git remote, possibly SSH.</param>
    /// <returns>The canonical web address or null for other hosts.</returns>
    internal static Uri? FromRemote(string remote)
    {
        if (!Uri.TryCreate(Normalize(remote), UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "ssh") || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        {
            return null;
        }

        uri = RepositoryCatalog.CanonicalAzureUrl(uri);
        var parts = uri.AbsolutePath.TrimEnd('/').Split('/');
        var name = parts[^1];
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^".git".Length];
        }

        return name.Length == 0 || UnsafePath(parts) ? null : (uri.IdnHost, parts) switch
        {
            ("github.com", [_, var owner, _]) => new($"https://github.com/{owner}/{name}"),
            ("dev.azure.com", [_, var org, var project, "_git", _]) => new($"https://dev.azure.com/{org}/{project}/_git/{name}"),
            ("ssh.dev.azure.com", [_, "v3", var org, var project, _]) => new($"https://dev.azure.com/{org}/{project}/_git/{name}"),
            _ => null,
        };
    }

    /// <summary>Routes the section to its provider's full user interface.</summary>
    /// <param name="repository">Verified repository.</param>
    /// <param name="section">Selected page.</param>
    /// <returns>An HTTPS page inside the provider.</returns>
    internal static Uri Page(HostedRepository repository, string section)
    {
        var root = repository.Url.AbsoluteUri.TrimEnd('/');
        if (repository.Provider == GitHub)
        {
            return new(root + (section switch
            {
                "Issues" => "/issues",
                "Pull requests" => "/pulls",
                "Actions" => "/actions",
                "Discussions" => "/discussions",
                "Wiki" => "/wiki",
                "Agents" => "/agents",
                "Runners" => "/settings/actions/runners",
                _ => string.Empty,
            }));
        }

        var org = $"https://dev.azure.com/{Uri.EscapeDataString(repository.Organization)}";
        var project = $"{org}/{Uri.EscapeDataString(repository.Project)}";
        return new(section switch
        {
            "Issues" or "Discussions" => $"{project}/_workitems",
            "Pull requests" => $"{root}/pullrequests",
            "Actions" => $"{project}/_build",
            "Wiki" => $"{project}/_wiki",
            "Agents" => $"{org}/_settings/agentpools",
            _ => root,
        });
    }

    /// <summary>Converts provider SCP remotes into parseable addresses.</summary>
    /// <param name="remote">Current remote.</param>
    /// <returns>The normalized address.</returns>
    private static string Normalize(string remote)
    {
        const string git = "git@github.com:";
        const string azure = "git@ssh.dev.azure.com:v3/";
        var raw = remote.Trim().TrimEnd('/');
        if (raw.StartsWith(git, StringComparison.OrdinalIgnoreCase))
        {
            return $"https://github.com/{raw[git.Length..]}";
        }

        return raw.StartsWith(azure, StringComparison.OrdinalIgnoreCase) ? $"https://ssh.dev.azure.com/v3/{raw[azure.Length..]}" : raw;
    }

    /// <summary>Rejects ambiguous or empty repository segments.</summary>
    /// <param name="parts">Absolute path segments.</param>
    /// <returns>Whether a part is unsafe.</returns>
    private static bool UnsafePath(string[] parts)
    {
        foreach (var part in parts.AsSpan(1))
        {
            var value = Uri.UnescapeDataString(part);
            if (string.IsNullOrWhiteSpace(value) || value is "." or ".." || value.AsSpan().ContainsAny('/', '\\'))
            {
                return true;
            }

            foreach (var character in value)
            {
                if (char.IsControl(character))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
