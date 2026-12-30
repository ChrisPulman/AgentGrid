// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;

namespace AgentGrid.App.ViewModels;

/// <summary>Reviews and manages memory on the selected task's orchestrator.</summary>
/// <param name="selected">The selected task.</param>
/// <param name="call">The authenticated memory operation.</param>
internal sealed class TaskMemoryViewModel(Func<ThreadViewModel?> selected, Func<ThreadViewModel, string, string, Task<string>> call) : ViewModel
{
    /// <summary>Known local connection failure, never untrusted server text.</summary>
    internal const string Offline = "The task orchestrator is offline.";

    /// <summary>Explains the original opt-out without suggesting a network failure.</summary>
    private const string Disabled = "Shared memory is off for this task.";

    /// <summary>Most recent host-reported sharing state for display only.</summary>
    private bool? _reportedCloud;

    /// <summary>Task awaiting explicit opt-in.</summary>
    private Guid _enableTask;

    /// <summary>Whether the pending consent is for cloud export.</summary>
    private bool _enableCloud;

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

    /// <summary>Gets whether local memory has not been enabled.</summary>
    public bool IsDisabled
    {
        get;
        private set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(CanManage));
            Raise(nameof(CanEnableCloud));
        }
    } = selected() is { SharedMemory: false, Leader: not null };

    /// <summary>Gets whether memory actions apply to the current selection.</summary>
    public bool CanManage => HasTask && !IsDisabled;

    /// <summary>Gets whether consent is awaiting confirmation.</summary>
    public bool IsConfirmingEnable { get; private set => Set(ref field, value); }

    /// <summary>Gets whether hosted recall can be approved separately.</summary>
    public bool CanEnableCloud => CanManage && (_reportedCloud is false || (_reportedCloud is null && selected() is { SharedMemory: true, AllowCloudMemory: false }));

    /// <summary>Gets a result distinct from the health summary.</summary>
    public string Result { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether a successful status report is available for inspection.</summary>
    public bool HasReport { get; private set => Set(ref field, value); }

    /// <summary>Gets the sharing scope configured for the selected conversation.</summary>
    public string Sharing => _reportedCloud switch
    {
        true => "Cloud sharing allowed",
        false => "Cloud sharing off",
        _ => string.Empty,
    };

    /// <summary>Gets or sets a value indicating whether the fact is explicitly approved.</summary>
    public bool ApprovesFact { get; set => Set(ref field, value); }

    /// <summary>Gets the operation result and recovery guidance.</summary>
    public string Status { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the last inspected owner, scope, generation and provider diagnostics.</summary>
    public string Health { get; private set => Set(ref field, value); } = selected() is { SharedMemory: false, Leader: not null } ? Disabled : "Refresh to check memory.";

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
        _reportedCloud = null;
        Raise(nameof(HasTask));
        Raise(nameof(CanEnableCloud));
        CancelEnable();
        IsDisabled = selected() is { SharedMemory: false, Leader: not null };
        Raise(nameof(CanManage));
        CancelClear();
        Search = string.Empty;
        Fact = string.Empty;
        ApprovesFact = false;
        _snapshot = null;
        Health = IsDisabled ? Disabled : "The selected task changed. Refresh status to inspect its memory.";
        Status = Health;
        Result = string.Empty;
        HasReport = false;
        Raise(nameof(Sharing));
    }

    /// <summary>Requests confirmation for this exact task.</summary>
    internal void RequestEnable()
    {
        if ((!IsDisabled && !CanEnableCloud) || IsBusy || selected() is not { } thread)
        {
            return;
        }

        CancelClear();
        _enableCloud = !IsDisabled;
        _enableTask = thread.TaskId;
        IsConfirmingEnable = true;
    }

    /// <summary>Leaves the task unchanged.</summary>
    internal void CancelEnable() => IsConfirmingEnable = false;

    /// <summary>Enables the requested scope only after confirmation for the same selected task.</summary>
    /// <returns>The authenticated activation.</returns>
    internal async Task ConfirmEnableAsync()
    {
        if (!IsConfirmingEnable || (_enableCloud ? !CanEnableCloud : !IsDisabled) || selected()?.TaskId != _enableTask)
        {
            CancelEnable();
            return;
        }

        CancelEnable();
        var operation = _enableCloud ? HostCalls.EnableCloudMemory : HostCalls.EnableLocalMemory;
        await ExecuteAsync(operation, operation);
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
            Result = Status;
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
            Result = Status;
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
            Result = Status;
            return;
        }

        await ExecuteAsync("clear", "clear");
    }

    /// <summary>Checks for failures that can be retried by the operator.</summary>
    /// <param name="error">The failed host operation.</param>
    /// <returns>Whether recovery guidance is available.</returns>
    private static bool CanRetry(Exception error) => error is IOException or InvalidOperationException or OperationCanceledException;

    /// <summary>Marks the old status as stale until the same task reconnects.</summary>
    /// <param name="error">The failure.</param>
    /// <param name="operation">Requested operation.</param>
    /// <returns>Recovery guidance for the selected task.</returns>
    private static string FailureGuidance(Exception error, string operation) => error switch
    {
        OperationCanceledException => "Memory is degraded. The request was cancelled or timed out. Refresh status before retrying a write.",
        { Message: Offline } => "The task orchestrator is offline. Reconnect it in Grid, then refresh status.",
        { Message: "Project policy does not allow shared task memory." } => "Project policy prevents enabling memory. Check managed settings with the project owner.",
        { Message: HostCalls.MemoryUnavailable } => "This node could not verify memory access. Check the original Master and current orchestrator, then refresh status.",
        _ when error.Message.StartsWith("Automatic ReactiveMemory setup failed.", StringComparison.Ordinal) =>
            "ReactiveMemory setup failed. Check the orchestrator’s private storage and download access, then refresh status to retry.",
        _ when operation is HostCalls.EnableLocalMemory or HostCalls.EnableCloudMemory => "Activation could not be verified. Update the orchestrator if needed, then refresh status before retrying.",
        _ => "Memory access is degraded. Reconnect the task orchestrator and refresh status.",
    };

    /// <summary>Reads only the orchestrator's status header. Provider text never grants consent.</summary>
    /// <param name="response">The authenticated status report.</param>
    /// <returns>The reported scope or null for an older or unrecognized response.</returns>
    private static bool? ReadSharing(string response)
    {
        var lines = response.AsSpan().EnumerateLines();
        if (!lines.MoveNext() || !lines.Current.StartsWith("Owner ", StringComparison.Ordinal))
        {
            return null;
        }

        var header = lines.Current;
        const string generation = " · generation ";
        var position = header.LastIndexOf(generation, StringComparison.Ordinal);
        if (position < 0)
        {
            return null;
        }

        var scope = header[(position + generation.Length)..];
        const string marker = " · cloud export ";
        var separator = scope.IndexOf(marker, StringComparison.Ordinal);
        var value = separator <= 0 || scope[..separator].ContainsAnyExceptInRange('0', '9')
            ? ReadOnlySpan<char>.Empty
            : scope[(separator + marker.Length)..];
        return value switch
        {
            "allowed" => true,
            "off" => false,
            _ => null,
        };
    }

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
            Result = Status;
            return;
        }

        if (text.Length > 4_000)
        {
            Status = "Limit memory text to 4,000 characters.";
            Result = Status;
            return;
        }

        var taskId = thread.TaskId;
        var revision = _selectionRevision;
        IsBusy = true;
        try
        {
            var response = await call(thread, operation, text);
            if ((revision, taskId) == (_selectionRevision, selected()?.TaskId))
            {
                ShowResponse(taskId, operation, response);
            }
        }
        catch (Exception exception) when (CanRetry(exception))
        {
            if ((revision, taskId) != (_selectionRevision, selected()?.TaskId))
            {
                return;
            }

            ShowFailure(exception, taskId, operation);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Updates the health summary only for verified status results.</summary>
    /// <param name="taskId">The current task.</param>
    /// <param name="operation">Requested action.</param>
    /// <param name="response">Authenticated response.</param>
    private void ShowResponse(Guid taskId, string operation, string response)
    {
        Status = MemoryResults.Format(operation, response);
        if (operation is not ("status" or HostCalls.EnableLocalMemory or HostCalls.EnableCloudMemory))
        {
            Result = Status;
            return;
        }

        Result = string.Empty;
        _reportedCloud = ReadSharing(response);
        CancelEnable();
        IsDisabled = false;
        Raise(nameof(CanEnableCloud));
        _snapshot = (taskId, response);
        Health = response;
        HasReport = true;
        Raise(nameof(Sharing));
    }

    /// <summary>Shows one safe diagnostic without reflecting transport data or secrets.</summary>
    /// <param name="error">The failed operation.</param>
    /// <param name="taskId">The checked task.</param>
    /// <param name="operation">The action requested.</param>
    private void ShowFailure(Exception error, Guid taskId, string operation)
    {
        CancelEnable();
        CancelClear();
        if (error.Message == HostCalls.MemoryDisabled)
        {
            IsDisabled = true;
            _snapshot = null;
            Health = Disabled;
        }
        else
        {
            Health = FailureGuidance(error, operation);
            if (_snapshot is { } prior && prior.Task == taskId)
            {
                Health += $"\nLast known status (may be outdated) · {prior.Status}";
            }
        }

        Status = Health;
        Result = string.Empty;
        HasReport = false;
        _reportedCloud = null;
        Raise(nameof(Sharing));
        Raise(nameof(CanEnableCloud));
    }
}
