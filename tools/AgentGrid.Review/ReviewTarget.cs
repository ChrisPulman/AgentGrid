// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AgentGrid.Review;

/// <summary>Identifies a single review approved by repository administrators.</summary>
/// <param name="Repository">Owner and repository.</param>
/// <param name="Number">The pull request.</param>
/// <param name="Sha">Its expected head commit.</param>
/// <param name="ProposeFix">Whether only a suggested patch was requested.</param>
internal sealed record ReviewTarget(string Repository, int Number, string Sha, bool ProposeFix)
{
    /// <summary>Characters in a Git object identifier.</summary>
    private static readonly SearchValues<char> HexDigits = SearchValues.Create("0123456789abcdefABCDEF");

    /// <summary>Characters in an owner or repository name.</summary>
    private static readonly SearchValues<char> NameCharacters = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_.");

    /// <summary>Gets the API path relative to the fixed GitHub origin.</summary>
    internal string Path => $"repos/{Repository}/pulls/{Number}";

    /// <summary>Validates the event before obtaining a token or opening a connection.</summary>
    /// <param name="read">Reads the workflow environment.</param>
    /// <returns>The requested review.</returns>
    /// <exception cref="InvalidOperationException">The target has not been opted into.</exception>
    internal static ReviewTarget Parse(Func<string, string> read)
    {
        const int ShaLength = 40;
        var repository = read("GITHUB_REPOSITORY");
        var sha = read("REVIEW_SHA");
        var mode = read("GITHUB_EVENT_NAME");
        if (!ValidRepository(repository) || repository != read("REVIEW_REPOSITORY") || repository != read("REVIEW_SOURCE")
            || mode is not ("pull_request_target" or "workflow_dispatch")
            || !int.TryParse(read("REVIEW_NUMBER"), NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number <= 0
            || sha.Length != ShaLength || sha.AsSpan().ContainsAnyExcept(HexDigits))
        {
            throw new InvalidOperationException("This repository, event or commit is not eligible for review.");
        }

        return new(repository, number, sha, mode == "workflow_dispatch");
    }

    /// <summary>Rechecks the source and target repositories as well as the head commit.</summary>
    /// <param name="pull">The live pull request.</param>
    /// <exception cref="InvalidOperationException">A fork, a closed request or a different commit was found.</exception>
    internal void Verify(JsonNode pull)
    {
        if ((string?)pull["state"] != "open" || (string?)pull["head"]?["sha"] != Sha
            || (string?)pull["head"]?["repo"]?["full_name"] != Repository || (string?)pull["base"]?["repo"]?["full_name"] != Repository)
        {
            throw new InvalidOperationException("The pull request was closed, came from a fork or has changed.");
        }
    }

    /// <summary>Rejects path syntax other than the two GitHub name components.</summary>
    /// <param name="value">The repository slug.</param>
    /// <returns>Whether the slug is safe in an API path.</returns>
    private static bool ValidRepository(string value)
    {
        var names = value.Split('/');
        return names is [_, _] && Array.TrueForAll(names, static name => name is not ("" or "." or "..") && !name.AsSpan().ContainsAnyExcept(NameCharacters));
    }
}
