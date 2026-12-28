// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.App.Services.Automation;

/// <summary>Signed event-specific routing field validation.</summary>
internal static partial class HookValidator
{
    /// <summary>Selects a supported signed event shape.</summary>
    /// <param name="root">The signed root object.</param>
    /// <param name="eventName">The event header.</param>
    /// <param name="repository">The validated repository.</param>
    /// <param name="action">The signed action.</param>
    /// <returns>The bounded event fields.</returns>
    /// <exception cref="InvalidDataException">The event is unsupported.</exception>
    private static HookData ReadEvent(JsonElement root, string eventName, string repository, string action)
    {
        switch (eventName)
        {
            case "issues":
            {
                return ReadIssue(root, repository, action);
            }

            case PullRequestField:
            {
                return ReadPullRequest(root, repository, action);
            }

            case CheckRunField:
            {
                return ReadCheck(root, repository, action);
            }

            default:
            {
                throw new InvalidDataException("Unsupported webhook event.");
            }
        }
    }

    /// <summary>Reads an issue event without accepting a pull request payload.</summary>
    /// <param name="root">The signed root.</param>
    /// <param name="repository">The repository name.</param>
    /// <param name="action">The signed action.</param>
    /// <returns>The event fields.</returns>
    private static HookData ReadIssue(JsonElement root, string repository, string action)
    {
        ValidateAction(
            action,
        [
            "opened", "edited", "deleted", "transferred", "pinned", "unpinned", "closed", "reopened", "assigned", "unassigned",
            "labeled", "unlabeled", "locked", "unlocked", "milestoned", "demilestoned", "typed", "untyped",
        ]);
        Reject(root, PullRequestField, CheckRunField);
        var issue = Object(root, IssueField);
        Reject(issue, PullRequestField, CheckRunField);
        return new(repository, action, Number(issue), string.Empty, string.Empty, string.Empty, string.Empty);
    }

    /// <summary>Reads a pull request and its complete head commit.</summary>
    /// <param name="root">The signed root.</param>
    /// <param name="repository">The repository name.</param>
    /// <param name="action">The signed action.</param>
    /// <returns>The event fields.</returns>
    /// <exception cref="InvalidDataException">The signed numbers disagree.</exception>
    private static HookData ReadPullRequest(JsonElement root, string repository, string action)
    {
        ValidateAction(
            action,
        [
            "assigned", "unassigned", "labeled", "unlabeled", "opened", "edited", "closed", "reopened", "synchronize",
            "converted_to_draft", "locked", "unlocked", "enqueued", "dequeued", "milestoned", "demilestoned", "ready_for_review",
            "review_requested", "review_request_removed", "auto_merge_enabled", "auto_merge_disabled",
        ]);
        Reject(root, IssueField, CheckRunField);
        var pullRequest = Object(root, PullRequestField);
        var number = Number(pullRequest);
        var commit = ReadCommit(Object(pullRequest, "head"), "sha");
        if (Number(root) != number)
        {
            throw new InvalidDataException("Pull request numbers do not agree.");
        }

        return new(repository, action, number, commit, string.Empty, string.Empty, string.Empty);
    }

    /// <summary>Reads a completed check run.</summary>
    /// <param name="root">The signed root.</param>
    /// <param name="repository">The repository name.</param>
    /// <param name="action">The signed action.</param>
    /// <returns>The event fields.</returns>
    /// <exception cref="InvalidDataException">The check is incomplete.</exception>
    private static HookData ReadCheck(JsonElement root, string repository, string action)
    {
        Reject(root, IssueField, PullRequestField);
        var run = Object(root, CheckRunField);
        if (action != Completed || Text(run, "status", StateLength) != Completed)
        {
            throw new InvalidDataException("Only completed check runs are supported.");
        }

        var commit = ReadCommit(run, "head_sha");
        var check = Text(run, "name", CheckLength);
        var outcome = Text(run, "conclusion", StateLength);
        ValidateAction(
            outcome,
        [
            "success", "failure", "neutral", "cancelled", "skipped", "timed_out", "action_required", "stale", "startup_failure",
        ]);
        return new(repository, action, 0, commit, check, outcome, string.Empty);
    }

    /// <summary>Checks a signed action against known supported values.</summary>
    /// <param name="action">The action or check conclusion.</param>
    /// <param name="supported">The accepted values.</param>
    /// <exception cref="InvalidDataException">The value is unsupported.</exception>
    private static void ValidateAction(string action, ReadOnlySpan<string> supported)
    {
        foreach (var value in supported)
        {
            if (string.Equals(action, value, StringComparison.Ordinal))
            {
                return;
            }
        }

        throw new InvalidDataException("Unsupported signed webhook action or conclusion.");
    }
}
