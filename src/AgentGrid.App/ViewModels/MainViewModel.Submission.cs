// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Submits reviewed composer text to the grid.</summary>
internal sealed partial class MainViewModel
{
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

        if (thread is { IsActive: true })
        {
            if (!RejectActiveCommand())
            {
                await SteerAsync(thread, prompt);
            }

            return;
        }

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
}
