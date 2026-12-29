// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Submits reviewed composer text to the grid.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Sends the prompt using the chosen default action.</summary>
    /// <returns>The submission.</returns>
    internal Task SubmitAsync() => QueuesByDefault ? QueueAsync() : SendAsync();

    /// <summary>Confines queued prompts to project context, including the keyboard shortcut.</summary>
    /// <returns>The submission.</returns>
    internal Task QueueAsync() => Selected?.WorkerContext is null ? QueueProjectAsync() : SendAsync();

    /// <summary>Gives the text of the prompt to the grid.</summary>
    /// <returns>A task that ends when the grid has it.</returns>
    internal async Task SendAsync()
    {
        var prompt = Composer.GetPrompt();
        if (!CanSubmit(prompt))
        {
            return;
        }

        var thread = FindContinued();
        if (Selected?.WorkerContext is { } worker && !CheckContext(thread, worker))
        {
            Error = "This assignment is no longer active in the current project. Select the orchestrator or an active worker.";
            return;
        }

        if (thread is { IsActive: true })
        {
            if (Composer.HasDevice)
            {
                Error = "Queue this draft to start a new task with the device, or remove the selection to steer this task.";
                return;
            }

            if (!RejectActiveCommand())
            {
                await SteerAsync(thread, prompt);
            }

            return;
        }

        await SubmitProjectAsync(prompt, thread);
    }

    /// <summary>Puts what the user has written behind the task that runs. Without one, it starts now.</summary>
    /// <returns>A task that ends when it is in the queue.</returns>
    private async Task QueueProjectAsync()
    {
        var prompt = Composer.GetPrompt();
        if (RejectSecrets(prompt))
        {
            return;
        }

        if (FindContinued() is not { IsActive: true } thread)
        {
            await SendAsync();
            return;
        }

        if (prompt.Length == 0 || IsSending || RejectActiveCommand())
        {
            return;
        }

        IsSending = true;
        try
        {
            thread.Queue.Add(await CreateTaskAsync(prompt, _line.List(FindPlace(thread) ?? Projects.Selected)));
            SaveQueues();
            Error = string.Empty;
            Composer.Clear();
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Error = $"The task was not put in the queue: {exception.Message}";
        }
        finally
        {
            IsSending = false;
        }

        // The task before may have ended while the files were on their way.
        Advance(thread);
    }

    /// <summary>Starts a new turn after the active steering path has been excluded.</summary>
    /// <param name="prompt">The reviewed prompt.</param>
    /// <param name="thread">Optional previous turn.</param>
    /// <returns>The submission.</returns>
    private async Task SubmitProjectAsync(string prompt, ThreadViewModel? thread)
    {
        var project = Projects.Selected;
        var account = NextAccount;
        var line = ComposerLine(thread, out var problem);
        if (line.Length == 0)
        {
            Error = problem;
            return;
        }

        IsSending = true;
        try
        {
            var command = ResolveCommand(ref line, thread);

            var task = await CreateTaskAsync(prompt, line);
            if (!AccountStillValid(account, project, thread, line[0]))
            {
                return;
            }

            if (Start(task, line, thread, project, command, account is not null) is { } started)
            {
                ConsumeAccount();
                ShowStarted(started);
            }
            else
            {
                Error = $"{FindHost(line[0].HostId)?.Name} was disconnected.";
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Error = $"The task was not sent: {exception.Message}";
        }
        finally
        {
            IsSending = false;
        }
    }

    /// <summary>Checks the original assignment before sending a reviewed prompt.</summary>
    /// <param name="thread">Conversation receiving the message.</param>
    /// <param name="worker">Worker selected before any uploads.</param>
    /// <returns>Whether the destination is still current.</returns>
    private bool CheckContext(ThreadViewModel? thread, LaneViewModel? worker) =>
        thread is { IsActive: true } && thread == FindContinued() && thread.WorkerContext == worker && (worker is null || thread.IsCurrentWorker(worker));
}
