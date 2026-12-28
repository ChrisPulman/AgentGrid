// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;

namespace AgentGrid.App.Services;

/// <summary>Parses bounded prompt-only links without resolving remote content.</summary>
internal static class PromptLinkReader
{
    /// <summary>The only two permitted parameters are text and expiry.</summary>
    private const int ParameterCount = 2;

    /// <summary>The maximum URI length.</summary>
    private const int MaximumLength = 16_000;

    /// <summary>Reads an expiring prompt URI.</summary>
    /// <param name="link">The URI selected by the user.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The draft text.</returns>
    /// <exception cref="ArgumentException">The URI or its parameters are invalid.</exception>
    internal static string Read(string link, DateTimeOffset now)
    {
        var uri = ReadUri(link);
        var values = ReadParameters(uri.Query);
        if (values.Count != ParameterCount || !values.TryGetValue("text", out var text) || string.IsNullOrWhiteSpace(text)
            || !values.TryGetValue("expires", out var expiry) || !long.TryParse(expiry, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || seconds <= now.ToUnixTimeSeconds())
        {
            throw new ArgumentException("The prompt link is expired or does not contain text and expiry only.");
        }

        return text;
    }

    /// <summary>Checks the URI shape.</summary>
    /// <param name="link">The URI.</param>
    /// <returns>The parsed URI.</returns>
    /// <exception cref="ArgumentException">The URI is not a prompt-only link.</exception>
    private static Uri ReadUri(string link)
    {
        if (link.Length > MaximumLength || !Uri.TryCreate(link, UriKind.Absolute, out var uri)
            || uri.Scheme != "agentgrid" || uri.Host != "prompt" || uri.UserInfo.Length > 0 || uri.Fragment.Length > 0 || uri.AbsolutePath is not ("" or "/"))
        {
            throw new ArgumentException("Use an agentgrid://prompt link containing text and an expiry.");
        }

        return uri;
    }

    /// <summary>Rejects duplicate and malformed query values.</summary>
    /// <param name="query">The encoded parameters.</param>
    /// <returns>The decoded values.</returns>
    /// <exception cref="ArgumentException">A parameter is malformed or repeated.</exception>
    private static Dictionary<string, string> ReadParameters(string query)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', ParameterCount);
            if (pair.Length != ParameterCount || !values.TryAdd(pair[0], Uri.UnescapeDataString(pair[1])))
            {
                throw new ArgumentException("The prompt link contains repeated or incomplete parameters.");
            }
        }

        return values;
    }
}
