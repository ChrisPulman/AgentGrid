// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Controls reviewed budget recovery.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Applies the values visible in the budget editor to a paused task and resumes it.</summary>
    internal void ApplyTaskBudget()
    {
        if (Selected is not { CanResume: true } thread)
        {
            Error = "Pause the task before changing its budget.";
            return;
        }

        try
        {
            var budget = Composer.Budget.Read();
            Error = FindHost(thread.HostId)?.Link.SetTaskBudget(new(thread.TaskId, budget)) == true
                ? string.Empty
                : "The task host cannot be reached. The budget remains unchanged.";
        }
        catch (InvalidOperationException exception)
        {
            Error = exception.Message;
        }
    }
}
