// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Reviews retained local turn recovery without changing the original conversation.</summary>
/// <param name="main">The master that owns the review and composer.</param>
internal sealed class CheckpointReview(MainViewModel main)
{
    /// <summary>Lists turns from the host that led this task.</summary>
    /// <param name="thread">The task.</param>
    /// <returns>The retained turns.</returns>
    internal async Task<TurnCheckpoint[]> ListAsync(ThreadViewModel thread)
    {
        var answer = await CallAsync(thread, ProjectAction.ListCheckpoints, thread.TaskId);
        return answer?.Checkpoints ?? [];
    }

    /// <summary>Previews an explicit recovery choice before confirmation.</summary>
    /// <param name="thread">The stopped task.</param>
    /// <param name="turn">The selected turn.</param>
    /// <param name="files">Whether files rather than a new conversation draft are selected.</param>
    /// <param name="paths">The explicit selection, or all changed files.</param>
    /// <returns>The operation.</returns>
    internal async Task ReviewAsync(ThreadViewModel thread, TurnCheckpoint turn, bool files, string[]? paths = null)
    {
        if (thread.IsActive)
        {
            main.Confirm.Tell("Stop this task first", "Checkpoint restore is available after the task has stopped.");
            return;
        }

        var selected = files ? paths ?? turn.Paths : [];
        var answer = await CallAsync(thread, ProjectAction.PreviewCheckpoint, turn.Id, selected);
        if (answer is null)
        {
            return;
        }

        turn = answer.Checkpoints[0];

        var text = files
            ? $"Restore these files to their contents before the selected turn?\n\n{string.Join("\n", selected)}\n\n"
            : $"Prepare a new conversation draft at this position?\n\n{turn.History}\n\n";
        main.Confirm.Ask("Review turn recovery", text + answer.Text, files ? "Restore files" : "Prepare draft", () =>
        {
            if (files)
            {
                _ = RestoreAsync(thread, turn, selected);
            }
            else if (main.Composer.HasDraft)
            {
                main.Confirm.Tell("Keep your draft first", "Send or clear the current draft before preparing a recovered conversation.");
            }
            else
            {
                main.StartNew();
                main.Composer.Prompt = $"Continue from this retained conversation position.\n\n{turn.History}";
            }
        });
    }

    /// <summary>Rechecks selected files after confirmation.</summary>
    /// <param name="thread">The task.</param>
    /// <param name="turn">The reviewed turn.</param>
    /// <param name="paths">The reviewed selection.</param>
    /// <returns>The operation.</returns>
    private async Task RestoreAsync(ThreadViewModel thread, TurnCheckpoint turn, string[] paths)
    {
        if (thread.IsActive)
        {
            main.Confirm.Tell("Stop this task first", "The task started again after the preview.");
            return;
        }

        if (await CallAsync(thread, ProjectAction.RestoreCheckpoint, turn.Id, paths) is not null)
        {
            main.Confirm.Tell("Turn files restored", "The original conversation is retained. Review the project changes before continuing.");
        }
    }

    /// <summary>Uses the authenticated project channel and existing permission checks.</summary>
    /// <param name="thread">The task.</param>
    /// <param name="action">The operation.</param>
    /// <param name="id">The task or turn identifier.</param>
    /// <param name="paths">The selected files.</param>
    /// <returns>The answer, or none after a failure.</returns>
    private async Task<ProjectAnswer?> CallAsync(ThreadViewModel thread, ProjectAction action, Guid id, string[]? paths = null)
    {
        if (thread.Project is not { } project || main.FindHost(thread.HostId) is not { IsOnline: true } host || project.FindFolder(thread.HostId) is not { Length: > 0 } folder)
        {
            main.Confirm.Tell("Checkpoint host unavailable", "Reconnect the computer that led this task with its original project folder. Recovery never switches to a different host.");
            return null;
        }

        try
        {
            var answer = await HostCalls.RunProjectAsync(host.Link, new(action, folder) { Name = id.ToString("N"), Paths = paths ?? [] }, CancellationToken.None);
            if (answer.Problem.Length == 0)
            {
                return answer;
            }

            main.Confirm.Tell("Checkpoint recovery unavailable", answer.Problem);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or OperationCanceledException)
        {
            main.Confirm.Tell("Checkpoint recovery unavailable", exception.Message);
        }

        return null;
    }
}
