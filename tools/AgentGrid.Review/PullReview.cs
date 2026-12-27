// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json.Nodes;

namespace AgentGrid.Review;

/// <summary>Reads the live diff and refreshes line comments only for the exact repository and head.</summary>
/// <param name="target">The event identity.</param>
/// <param name="client">The repository-scoped client.</param>
internal sealed class PullReview(ReviewTarget target, HttpClient client)
{
    /// <summary>Reviews the selected change or returns a proposed patch for human inspection.</summary>
    /// <param name="ask">Runs a read-only task on the isolated grid.</param>
    /// <param name="token">Cancels the review.</param>
    /// <returns>A proposal only for a manual fix request.</returns>
    internal async Task<string?> RunAsync(Func<string, CancellationToken, Task<string>> ask, CancellationToken token)
    {
        await CheckAsync(token).ConfigureAwait(false);
        var patch = new ReviewPatch();
        foreach (var file in await ListAsync("files", token).ConfigureAwait(false))
        {
            patch.Add(file);
        }

        await CheckAsync(token).ConfigureAwait(false);
        var answer = await ask(patch.Prompt(target), token).ConfigureAwait(false);
        await CheckAsync(token).ConfigureAwait(false);
        if (target.ProposeFix)
        {
            return ReviewNotes.Literal(answer);
        }

        var notes = ReviewNotes.Parse(answer, patch);
        var obsolete = new List<long>();
        foreach (var comment in await ListAsync("comments", token).ConfigureAwait(false))
        {
            var id = notes.Reconcile(comment, target.Sha);
            if (id > 0)
            {
                obsolete.Add(id);
            }
        }

        await PublishAsync(notes, obsolete, token).ConfigureAwait(false);
        return null;
    }

    /// <summary>Verifies the head immediately before sharing data or publishing a change.</summary>
    /// <param name="token">Stops the request.</param>
    /// <returns>The verification.</returns>
    private async Task CheckAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        target.Verify(JsonNode.Parse(await client.GetStringAsync(new Uri(target.Path, UriKind.Relative), token).ConfigureAwait(false))!);
    }

    /// <summary>Reads all pages before changing any results.</summary>
    /// <param name="resource">The GitHub subresource.</param>
    /// <param name="token">Stops the request.</param>
    /// <returns>All records in the supported range.</returns>
    /// <exception cref="InvalidDataException">Review would be incomplete.</exception>
    private async Task<List<JsonNode>> ListAsync(string resource, CancellationToken token)
    {
        const int PageSize = 100;
        const int MaxPages = 20;
        var result = new List<JsonNode>();
        for (var page = 1; page <= MaxPages; page++)
        {
            var path = $"{target.Path}/{resource}?per_page={PageSize}&page={page}";
            var chunk = JsonNode.Parse(await client.GetStringAsync(new Uri(path, UriKind.Relative), token).ConfigureAwait(false))!.AsArray();
            foreach (var item in chunk)
            {
                result.Add(item!);
            }

            if (chunk.Count < PageSize)
            {
                return result;
            }
        }

        throw new InvalidDataException("Too many files or review comments to process safely.");
    }

    /// <summary>Posts validated notes before removing superseded copies so an interrupted refresh can be retried.</summary>
    /// <param name="notes">Current findings.</param>
    /// <param name="obsolete">Outdated bot comments.</param>
    /// <param name="token">Stops publication.</param>
    /// <returns>The updates.</returns>
    private async Task PublishAsync(ReviewNotes notes, List<long> obsolete, CancellationToken token)
    {
        foreach (var ((path, line), body) in notes.Pending)
        {
            await CheckAsync(token).ConfigureAwait(false);
            var payload = new JsonObject { ["commit_id"] = target.Sha, [nameof(path)] = path, [nameof(line)] = line, ["side"] = "RIGHT", [nameof(body)] = body };
            using var content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await client.PostAsync(new Uri($"{target.Path}/comments", UriKind.Relative), content, token).ConfigureAwait(false);
            _ = response.EnsureSuccessStatusCode();
        }

        foreach (var id in obsolete)
        {
            await CheckAsync(token).ConfigureAwait(false);
            using var response = await client.DeleteAsync(new Uri($"repos/{target.Repository}/pulls/comments/{id}", UriKind.Relative), token).ConfigureAwait(false);
            _ = response.EnsureSuccessStatusCode();
        }
    }
}
