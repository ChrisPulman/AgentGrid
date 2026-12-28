// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Decodes GitLab review identities and authoritative merge gates.</summary>
internal sealed partial class GitLabForge
{
    /// <summary>Builds a project resource path with the namespace encoded once.</summary>
    /// <param name="target">The selected project.</param>
    /// <returns>The API project path.</returns>
    private static string Project(ForgeTarget target) => $"projects/{Uri.EscapeDataString(target.Repository)}";

    /// <summary>Builds a request resource path.</summary>
    /// <param name="target">The selected project.</param>
    /// <param name="number">The project-local identifier.</param>
    /// <returns>The API request path.</returns>
    /// <exception cref="InvalidOperationException">The request number is invalid.</exception>
    private static string Request(ForgeTarget target, int number) => number > 0
        ? $"{Project(target)}/{Requests}/{number.ToString(CultureInfo.InvariantCulture)}"
        : throw new InvalidOperationException("Choose an existing merge request.");

    /// <summary>Reads the fields common to list and detail results.</summary>
    /// <param name="item">A request object.</param>
    /// <returns>The navigation data.</returns>
    private static ForgeChange Change(JsonElement item) => new(
        Number(item, "iid"),
        Required(item, "title"),
        Required(item, "source_branch"),
        Required(item, "target_branch"),
        Required(item, "web_url"),
        Required(item, "sha"),
        Flag(item, "draft") || Flag(item, "work_in_progress"),
        Number(item, "source_project_id") != Number(item, "target_project_id"));

    /// <summary>Parses a complete bounded API response.</summary>
    /// <param name="value">The CLI output.</param>
    /// <returns>The owned document.</returns>
    /// <exception cref="InvalidOperationException">The response exceeds its budget.</exception>
    private static JsonDocument Parse(string value) => value.Length <= MaximumResponse
        ? JsonDocument.Parse(value)
        : throw new InvalidOperationException("The GitLab response exceeds the review limit.");

    /// <summary>Reads an optional object without conflating it with an affirmative permission.</summary>
    /// <param name="item">The parent object.</param>
    /// <param name="name">The child name.</param>
    /// <returns>The object or an undefined element.</returns>
    private static JsonElement Object(JsonElement item, string name) => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value)
        ? value
        : default;

    /// <summary>Reads an optional string.</summary>
    /// <param name="item">The JSON object.</param>
    /// <param name="name">The property name.</param>
    /// <returns>The string or an empty value.</returns>
    private static string Text(JsonElement item, string name)
    {
        var value = Object(item, name);
        return value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
    }

    /// <summary>Requires an identity field rather than synthesizing one.</summary>
    /// <param name="item">The JSON object.</param>
    /// <param name="name">The property name.</param>
    /// <returns>The nonempty field.</returns>
    /// <exception cref="InvalidOperationException">The field is absent.</exception>
    private static string Required(JsonElement item, string name)
    {
        var value = Text(item, name);
        return value.Length > 0 ? value : throw new InvalidOperationException($"GitLab omitted the required {name} field. Refresh the review.");
    }

    /// <summary>Reads only an explicit affirmative boolean.</summary>
    /// <param name="item">The JSON object.</param>
    /// <param name="name">The property name.</param>
    /// <returns>Whether the property is true.</returns>
    private static bool Flag(JsonElement item, string name) => Object(item, name).ValueKind == JsonValueKind.True;

    /// <summary>Reads an integer identifier.</summary>
    /// <param name="item">The JSON object.</param>
    /// <param name="name">The property name.</param>
    /// <returns>The identifier, or zero if absent.</returns>
    private static int Number(JsonElement item, string name)
    {
        var value = Object(item, name);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : 0;
    }

    /// <summary>Formats a comment with its author, diff position and direct link.</summary>
    /// <param name="note">The discussion note.</param>
    /// <param name="body">The bounded comment text.</param>
    /// <param name="url">The merge request URL.</param>
    /// <returns>The visible thread evidence.</returns>
    private static ForgeSignal Discussion(JsonElement note, string body, string url)
    {
        var unresolved = Flag(note, "resolvable") && !Flag(note, "resolved");
        var position = Object(note, "position");
        var file = Text(position, "new_path");
        file = file.Length > 0 ? file : Text(position, "old_path");
        var line = Number(position, "new_line");
        line = line > 0 ? line : Number(position, "old_line");
        var location = file.Length == 0 ? string.Empty : $"{file}:{line.ToString(CultureInfo.InvariantCulture)}\n";
        var author = Text(Object(note, "author"), "username");
        return new(
            $"@{author}",
            unresolved ? "Unresolved" : "Comment",
            $"{location}{body}",
            $"{url}#note_{Number(note, "id").ToString(CultureInfo.InvariantCulture)}",
            unresolved,
            true);
    }

    /// <summary>Requires authoritative permission, preparation and branch protection results.</summary>
    /// <param name="item">The merge request object.</param>
    /// <param name="change">The navigation data.</param>
    /// <param name="signals">The complete discussion and check collection.</param>
    /// <returns>An empty string only when the request may be merged.</returns>
    private static string Gate(JsonElement item, ForgeChange change, List<ForgeSignal> signals)
    {
        var state = RequestGate(item, change);
        if (state.Length != 0)
        {
            return state;
        }

        foreach (var signal in signals)
        {
            if (signal.Thread && signal.Failed)
            {
                return "Resolve the outstanding review discussions before merging.";
            }

            if (!signal.Thread && signal.State is not (Success or Skipped or OptionalJob))
            {
                return "The current pipeline and all jobs must finish successfully before merging.";
            }
        }

        return string.Empty;
    }

    /// <summary>Reads the server's current mergeability and selected account permission.</summary>
    /// <param name="item">The merge request.</param>
    /// <param name="change">The branch identities.</param>
    /// <returns>The blocking reason, or an empty value.</returns>
    private static string RequestGate(JsonElement item, ForgeChange change)
    {
        if (Text(item, "state") != "opened" || change.Draft || change.Fork)
        {
            return "Choose an open, ready merge request whose source belongs to this project.";
        }

        if (!Flag(Object(item, "user"), "can_merge"))
        {
            return "The selected GitLab account cannot merge this request.";
        }

        if (!Flag(item, "blocking_discussions_resolved"))
        {
            return "GitLab has not confirmed that blocking discussions are resolved.";
        }

        var status = Text(item, "detailed_merge_status");
        return status == "mergeable" ? string.Empty : $"GitLab merge gate: {(status.Length == 0 ? "unknown" : status)}. Refresh after resolving it.";
    }
}
