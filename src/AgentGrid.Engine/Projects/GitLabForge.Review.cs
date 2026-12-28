// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Collects actionable CI and discussion evidence with conservative merge gates.</summary>
internal sealed partial class GitLabForge
{
    /// <summary>The GitLab successful state.</summary>
    private const string Success = "success";

    /// <summary>The GitLab skipped state.</summary>
    private const string Skipped = "skipped";

    /// <summary>The GitLab failed state.</summary>
    private const string Failed = "failed";

    /// <summary>The GitLab canceled state.</summary>
    private const string Canceled = "canceled";

    /// <summary>A job that GitLab explicitly permits to remain incomplete or fail.</summary>
    private const string OptionalJob = "optional";

    /// <summary>Reads the latest pipeline and every non-retried job.</summary>
    /// <param name="target">The selected project and account.</param>
    /// <param name="item">The merge request object.</param>
    /// <param name="signals">The collected check evidence.</param>
    /// <param name="token">Cancels API requests.</param>
    /// <returns>The pending read.</returns>
    private async Task ChecksAsync(ForgeTarget target, JsonElement item, List<ForgeSignal> signals, CancellationToken token)
    {
        var pipeline = Object(item, "head_pipeline");
        if (pipeline.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return;
        }

        var state = Required(pipeline, "status");
        var pipelineId = Number(pipeline, "id");
        var projectId = Number(pipeline, "project_id");
        var owner = projectId > 0 ? $"projects/{projectId.ToString(CultureInfo.InvariantCulture)}" : Project(target);
        var check = new ForgeSignal("Pipeline", state, $"Commit {Required(pipeline, "sha")}", Text(pipeline, "web_url"), state is Failed or Canceled, false);
        signals.Add(check);
        var jobs = await PagesAsync(target, $"{owner}/pipelines/{pipelineId.ToString(CultureInfo.InvariantCulture)}/jobs?include_retried=false", token).ConfigureAwait(false);
        foreach (var job in jobs)
        {
            var jobState = Required(job, "status");
            var failed = jobState is Failed or Canceled;
            var detail = $"Status {jobState} · Stage {Text(job, "stage")} · {Text(job, "failure_reason")}";
            var display = Flag(job, "allow_failure") && jobState is not (Success or Skipped) ? OptionalJob : jobState;
            signals.Add(new(Required(job, "name"), display, detail, Text(job, "web_url"), failed, false));
        }
    }

    /// <summary>Includes review comments and identifies each unresolved resolvable note.</summary>
    /// <param name="target">The selected project and account.</param>
    /// <param name="path">The merge request API path.</param>
    /// <param name="url">The merge request web URL.</param>
    /// <param name="signals">The collected discussion evidence.</param>
    /// <param name="token">Cancels API requests.</param>
    /// <returns>The pending read.</returns>
    /// <exception cref="InvalidOperationException">Discussion notes are malformed or exceed the display budget.</exception>
    private async Task DiscussionsAsync(ForgeTarget target, string path, string url, List<ForgeSignal> signals, CancellationToken token)
    {
        const int maximumNotes = 2000;
        const int maximumBody = 16_384;
        var discussions = await PagesAsync(target, $"{path}/discussions", token).ConfigureAwait(false);
        var count = 0;
        foreach (var discussion in discussions)
        {
            var notes = Object(discussion, "notes");
            if (notes.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidOperationException("GitLab returned an incomplete discussion.");
            }

            foreach (var note in notes.EnumerateArray())
            {
                if (Flag(note, "system"))
                {
                    continue;
                }

                count++;
                var body = Text(note, "body");
                if (count > maximumNotes || body.Length > maximumBody)
                {
                    throw new InvalidOperationException("GitLab discussions exceed the review limit. Open the merge request to read all comments.");
                }

                signals.Add(Discussion(note, body, url));
            }
        }
    }
}
