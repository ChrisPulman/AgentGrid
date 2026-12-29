// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Repositories;

/// <summary>Converts legacy Azure DevOps addresses to organization-scoped URLs before authentication.</summary>
internal static partial class RepositoryCatalog
{
    /// <summary>Reads a name, modern organization URL or legacy organization URL.</summary>
    /// <param name="value">The organization field.</param>
    /// <returns>The organization name, or empty for direct repository lookup.</returns>
    /// <exception cref="ArgumentException">The provider or path is invalid.</exception>
    internal static string AzureOrganization(string value)
    {
        var name = value.Trim();
        if (name.Length == 0 || !InvalidOrganization(name))
        {
            return name;
        }

        if (Uri.TryCreate(name, UriKind.Absolute, out var url) && !InvalidAddress(url))
        {
            var canonical = CanonicalAzureUrl(url);
            var part = canonical.AbsolutePath.Trim('/');
            if (canonical.IdnHost == "dev.azure.com" && part.Length != 0 && !InvalidOrganization(part))
            {
                return part;
            }
        }

        throw new ArgumentException("Enter a name, https://dev.azure.com/organization or https://organization.visualstudio.com.", nameof(value));
    }

    /// <summary>Maps an exact legacy organization host to the modern service.</summary>
    /// <param name="address">Repository or organization address.</param>
    /// <returns>Canonical address, preserving unrelated hosts for normal provider validation.</returns>
    internal static Uri CanonicalAzureUrl(Uri address)
    {
        const string suffix = ".visualstudio.com";
        const string collection = "/DefaultCollection/";
        if (!address.IdnHost.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            return address;
        }

        var org = address.IdnHost[..^suffix.Length];
        if (org.Length == 0 || InvalidOrganization(org))
        {
            return address;
        }

        var path = address.AbsolutePath;
        if (path.StartsWith(collection, StringComparison.OrdinalIgnoreCase))
        {
            path = path[(collection.Length - 1)..];
        }

        return new($"https://dev.azure.com/{org}{path}");
    }
}
