// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Repositories;

/// <summary>Validates provider addresses and local destination components.</summary>
internal static partial class RepositoryCatalog
{
    /// <summary>Checks the transport and credential fields.</summary>
    /// <param name="url">The supplied address.</param>
    /// <returns>Whether the address is invalid.</returns>
    private static bool InvalidAddress(Uri url) => url.Scheme != Uri.UriSchemeHttps || !url.IsDefaultPort || url.UserInfo.Length != 0 || url.Query.Length != 0 || url.Fragment.Length != 0;

    /// <summary>Checks a decoded path component.</summary>
    /// <param name="part">The component.</param>
    /// <returns>Whether the component is invalid.</returns>
    private static bool InvalidSegment(string part)
    {
        if (part.Length == 0 || part is "." or "..")
        {
            return true;
        }

        foreach (var character in part)
        {
            if (char.IsControl(character) || character is '/' or '\\')
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks an organization name.</summary>
    /// <param name="organization">The organization.</param>
    /// <returns>Whether it includes an invalid character.</returns>
    private static bool InvalidOrganization(string organization)
    {
        foreach (var character in organization)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '-')
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks a local folder component.</summary>
    /// <param name="name">The name.</param>
    /// <returns>Whether the component is unsafe.</returns>
    private static bool InvalidLocalName(string name) => name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.') || name.EndsWith(' ');

    /// <summary>Reads the first continuation header.</summary>
    /// <param name="values">The header values.</param>
    /// <returns>The first value or null.</returns>
    private static string? FirstValue(IEnumerable<string> values)
    {
        using var enumerator = values.GetEnumerator();
        return enumerator.MoveNext() ? enumerator.Current : null;
    }

    /// <summary>Checks the GitHub repository path shape.</summary>
    /// <param name="provider">The provider.</param>
    /// <param name="url">The address.</param>
    /// <param name="parts">The decoded path.</param>
    /// <returns>Whether this is a GitHub repository.</returns>
    private static bool IsGitHub(string provider, Uri url, string[] parts) => provider == GitHub
        && url.Host.Equals(GitHubHost, StringComparison.OrdinalIgnoreCase) && parts.Length == 2;

    /// <summary>Checks the Azure repository path shape.</summary>
    /// <param name="provider">The provider.</param>
    /// <param name="url">The address.</param>
    /// <param name="parts">The decoded path.</param>
    /// <returns>Whether this is an Azure repository.</returns>
    private static bool IsAzure(string provider, Uri url, string[] parts) => provider == "Azure DevOps"
        && url.Host.Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase) && parts.Length == AzureSegments && parts[2] == "_git";

    /// <summary>Builds a continuation query parameter.</summary>
    /// <param name="continuation">The continuation token.</param>
    /// <returns>The encoded query suffix.</returns>
    private static string ContinuationQuery(string? continuation) => continuation is null ? string.Empty : $"&continuationToken={Uri.EscapeDataString(continuation)}";
}
