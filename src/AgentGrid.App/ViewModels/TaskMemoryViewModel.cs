// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Reviews and manages memory on the selected task's orchestrator.</summary>
/// <param name="selected">The selected task.</param>
/// <param name="call">The authenticated memory operation.</param>
internal sealed class TaskMemoryViewModel(Func<ThreadViewModel?> selected, Func<ThreadViewModel, string, string, Task<string>> call) : ViewModel
{
    /// <summary>The revision of the selected task.</summary>
    private long _selectionRevision;

    /// <summary>The task whose deletion was requested.</summary>
    private Guid _confirmationTask;

    /// <summary>Most recent verified status for the selected task, never a search result.</summary>
    private (Guid Task, string Status)? _snapshot;

    /// <summary>Gets or sets the memory search.</summary>
    public string Search { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the fact reviewed by the user.</summary>
    public string Fact
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                ApprovesFact = false;
            }
        }
    } = string.Empty;

    /// <summary>Gets whether an operation has a selected conversation.</summary>
    public bool HasTask => selected() is not null;

    /// <summary>Gets a result distinct from the health summary.</summary>
    public string Result => Status == Health ? string.Empty : Status;

    /// <summary>Gets or sets a value indicating whether the fact is explicitly approved.</summary>
    public bool ApprovesFact { get; set => Set(ref field, value); }

    /// <summary>Gets the operation result and recovery guidance.</summary>
    public string Status
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(Result));
            }
        }
    } = string.Empty;

    /// <summary>Gets the last inspected owner, scope, generation and provider diagnostics.</summary>
    public string Health { get; private set => Set(ref field, value); } = "Refresh status to inspect the current memory owner and provider modes.";

    /// <summary>Gets guidance for retrying the authenticated status operation.</summary>
    public string Recovery { get; } = "Refresh status to retry pinned ReactiveMemory provisioning on the selected orchestrator. "
        + "Check network access and private storage permissions. Clear permanently deletes the conversation store.";

    /// <summary>Gets a value indicating whether a request is running.</summary>
    public bool IsBusy { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether clear confirmation is shown.</summary>
    public bool IsConfirmingClear { get; private set => Set(ref field, value); }

    /// <summary>Clears task-specific results, drafts, and approvals after selection changes.</summary>
    internal void SelectionChanged()
    {
        _selectionRevision++;
        Raise(nameof(HasTask));
        CancelClear();
        Search = string.Empty;
        Fact = string.Empty;
        ApprovesFact = false;
        _snapshot = null;
        Health = "The selected task changed. Refresh status to inspect its memory.";
        Status = Health;
        Raise(nameof(Result));
    }

    /// <summary>Reads status without changing memory.</summary>
    /// <returns>The operation.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal Task RefreshAsync() => ExecuteAsync("status", string.Empty);

    /// <summary>Searches approved facts.</summary>
    /// <returns>The operation.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal Task SearchAsync() => ExecuteAsync("recall", Search.Trim());

    /// <summary>Adds only a deliberately approved, bounded fact.</summary>
    /// <returns>The operation.</returns>
    internal async Task RememberAsync()
    {
        if (!ApprovesFact || string.IsNullOrWhiteSpace(Fact) || Fact.Length > 4_000)
        {
            Status = "Enter a fact of at most 4,000 characters and approve storing it first. Exclude secrets and personal data.";
            return;
        }

        await ExecuteAsync("remember", Fact.Trim());
        ApprovesFact = false;
    }

    /// <summary>Captures the exact task before asking to delete.</summary>
    internal void RequestClear()
    {
        if (selected() is not { } thread)
        {
            Status = "Select a task first.";
            return;
        }

        _confirmationTask = thread.TaskId;
        IsConfirmingClear = true;
    }

    /// <summary>Cancels deletion.</summary>
    internal void CancelClear() => IsConfirmingClear = false;

    /// <summary>Deletes only after confirmation for the same task.</summary>
    /// <returns>The operation.</returns>
    internal async Task ConfirmClearAsync()
    {
        if (!IsConfirmingClear)
        {
            return;
        }

        IsConfirmingClear = false;
        if (selected()?.TaskId != _confirmationTask)
        {
            Status = "The selected task changed. Review and request clear again.";
            return;
        }

        await ExecuteAsync("clear", "clear");
    }

    /// <summary>Checks for failures that can be retried by the operator.</summary>
    /// <param name="error">The failed host operation.</param>
    /// <returns>Whether recovery guidance is available.</returns>
    private static bool CanRetry(Exception error) => error is IOException or InvalidOperationException or OperationCanceledException;

    /// <summary>Runs a bounded operation and provides recovery guidance.</summary>
    /// <param name="operation">The memory operation.</param>
    /// <param name="text">The reviewed text.</param>
    /// <returns>The operation.</returns>
    private async Task ExecuteAsync(string operation, string text)
    {
        if (IsBusy)
        {
            return;
        }

        if (selected() is not { } thread)
        {
            Status = "Select a task first.";
            return;
        }

        if (text.Length > 4_000)
        {
            Status = "Limit memory text to 4,000 characters.";
            return;
        }

        var revision = _selectionRevision;
        IsBusy = true;
        try
        {
            var response = await call(thread, operation, text);
            if ((revision, thread.TaskId) == (_selectionRevision, selected()?.TaskId))
            {
                Status = MemoryResults.Format(operation, response);
                if (operation == "status")
                {
                    _snapshot = (thread.TaskId, response);
                    Health = response;
                }
            }
        }
        catch (Exception exception) when (CanRetry(exception))
        {
            if ((revision, thread.TaskId) != (_selectionRevision, selected()?.TaskId))
            {
                return;
            }

            Status = exception is OperationCanceledException
                ? "Memory request was cancelled or timed out. Reconnect the task orchestrator, then refresh status before retrying a write."
                : "Memory is unavailable. Reconnect the current task orchestrator and check task memory consent, owner permissions and provisioning, then refresh status.";
            Health = DisconnectedHealth(thread.TaskId);
        }
        finally
        {
            Raise(nameof(Result));
            IsBusy = false;
        }
    }

    /// <summary>Marks the old status as stale until the same task reconnects.</summary>
    /// <param name="task">Selected conversation task.</param>
    /// <returns>The recovery prompt and any prior status.</returns>
    private string DisconnectedHealth(Guid task)
    {
        const string guidance = "Memory is disconnected or degraded. Reconnect the orchestrator and refresh status.";
        return _snapshot is { } prior && prior.Task == task
            ? $"{guidance}\nLast known status (may be outdated) · {prior.Status}"
            : guidance;
    }
}
