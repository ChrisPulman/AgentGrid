// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Preserves remote check evidence, discussion and server merge requirements.</summary>
internal sealed partial class GitHubForge
{
    /// <summary>The GraphQL connection's object array.</summary>
    private const string Nodes = "nodes";

    /// <summary>Reads both resolved and unresolved review threads.</summary>
    /// <param name="threads">Bounded thread connection.</param>
    /// <param name="signals">The review evidence.</param>
    /// <returns>Whether all comments and threads were included.</returns>
    private static bool ReadThreads(JsonElement threads, List<ForgeSignal> signals)
    {
        var complete = Complete(threads);
        foreach (var thread in threads.GetProperty(Nodes).EnumerateArray())
        {
            var comments = thread.GetProperty("comments");
            complete &= Complete(comments);
            var detail = new StringBuilder();
            var url = string.Empty;
            foreach (var comment in comments.GetProperty(Nodes).EnumerateArray())
            {
                url = Text(comment, nameof(url));
                var author = comment.GetProperty("author");
                var login = author.ValueKind == JsonValueKind.Null ? "Deleted account" : Text(author, "login");
                _ = detail.Append(login).Append('\n').Append(Text(comment, "body")).Append('\n');
            }

            var resolved = Flag(thread, "isResolved");
            var state = resolved ? "Resolved" : "Unresolved";
            var location = Text(thread, "path");
            if (thread.TryGetProperty("line", out var line) && line.ValueKind == JsonValueKind.Number && line.TryGetInt32(out var number))
            {
                location = $"{location}:{number.ToString(CultureInfo.InvariantCulture)}";
            }

            signals.Add(new(location, state, detail.ToString().TrimEnd(), url, !resolved, true));
        }

        return complete;
    }

    /// <summary>Reads the last commit's run and status contexts.</summary>
    /// <param name="commits">The request's latest commit.</param>
    /// <param name="signals">The check evidence.</param>
    /// <returns>Whether every returned context is included.</returns>
    private static bool ReadChecks(JsonElement commits, List<ForgeSignal> signals)
    {
        var latest = commits.GetProperty(Nodes);
        if (latest.GetArrayLength() != 1)
        {
            return false;
        }

        var rollup = latest[0].GetProperty("commit").GetProperty("statusCheckRollup");
        if (rollup.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        var contexts = rollup.GetProperty("contexts");
        foreach (var item in contexts.GetProperty(Nodes).EnumerateArray())
        {
            signals.Add(ReadCheck(item));
        }

        return Complete(contexts);
    }

    /// <summary>Combines a check's conclusion and failure evidence.</summary>
    /// <param name="item">A CheckRun or StatusContext.</param>
    /// <returns>The display and targeted fix material.</returns>
    private static ForgeSignal ReadCheck(JsonElement item)
    {
        var statusContext = item.TryGetProperty("context", out _);
        var name = Text(item, statusContext ? "context" : "name");
        var state = Text(item, statusContext ? "state" : "conclusion");
        state = state.Length == 0 ? Text(item, "status") : state;
        var detail = statusContext ? Text(item, "description") : $"{Text(item, "title")}\n{Text(item, "summary")}\n{Text(item, "text")}".Trim();
        return new(name, state, detail, Text(item, statusContext ? "targetUrl" : "detailsUrl"), Failed(state), false);
    }

    /// <summary>Recognizes completed checks that need attention.</summary>
    /// <param name="state">GitHub conclusion or status.</param>
    /// <returns>Whether the result is a failure.</returns>
    private static bool Failed(string state) =>
        state is "FAILURE" or "ERROR" or "TIMED_OUT" or "CANCELLED" or "ACTION_REQUIRED" or "STARTUP_FAILURE" or "STALE";

    /// <summary>Requires the server's merge state and complete checks and threads.</summary>
    /// <param name="item">Fresh remote pull request.</param>
    /// <param name="complete">Whether all evidence is present.</param>
    /// <param name="signals">Checks and discussion.</param>
    /// <returns>An empty value only while merging is allowed.</returns>
    private static string ReadGate(JsonElement item, bool complete, List<ForgeSignal> signals)
    {
        if (!complete)
        {
            return "Review exceeds the inspection limit. Inspect all checks and threads on GitHub.";
        }

        if (Flag(item, "isDraft") || Text(item, "state") != "OPEN" || !Flag(item, "viewerCanUpdate"))
        {
            return "The request is a draft, closed or unavailable to this account.";
        }

        return Text(item, "mergeable") != "MERGEABLE" || Text(item, "mergeStateStatus") is not ("CLEAN" or "HAS_HOOKS")
            ? $"GitHub merge state is {Text(item, "mergeStateStatus")}. Refresh after satisfying the branch requirements."
            : SignalGate(item, signals);
    }

    /// <summary>Rejects outstanding review requests, failures and uncompleted checks.</summary>
    /// <param name="item">The remote review decision.</param>
    /// <param name="signals">The complete evidence.</param>
    /// <returns>The outstanding requirement.</returns>
    private static string SignalGate(JsonElement item, List<ForgeSignal> signals)
    {
        if (Text(item, "reviewDecision") is "CHANGES_REQUESTED" or "REVIEW_REQUIRED")
        {
            return "GitHub requires an approving review.";
        }

        foreach (var signal in signals)
        {
            if (signal.Failed)
            {
                return $"Resolve {signal.Name} before merging.";
            }

            if (!signal.Thread && signal.State is not ("SUCCESS" or "NEUTRAL" or "SKIPPED"))
            {
                return $"Wait for {signal.Name} to finish before merging.";
            }
        }

        return string.Empty;
    }
}
