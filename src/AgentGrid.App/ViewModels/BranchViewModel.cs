// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.App.Services;
using AgentGrid.Engine.Memory;
using AgentGrid.Engine.Orchestration;

namespace AgentGrid.App.ViewModels;

/// <summary>Collects an explicit branch request and keeps failures editable.</summary>
/// <param name="thread">The source conversation.</param>
internal sealed class BranchViewModel(ThreadViewModel thread) : ViewModel
{
    /// <summary>The maximum user-supplied summary length.</summary>
    private const int SummaryLimit = 4_000;

    /// <summary>The public context frozen at turn selection.</summary>
    private string _history = string.Empty;

    /// <summary>The explicitly reviewed file snapshot.</summary>
    private string _reference = string.Empty;

    /// <summary>The provider session offered at the time of account selection.</summary>
    private string _resume = string.Empty;

    /// <summary>Gets the source conversation for the selected activity summary.</summary>
    public ThreadViewModel Conversation => thread;

    /// <summary>Gets independent alternatives for this source conversation.</summary>
    public ComparisonViewModel Comparison { get; } = new(thread);

    /// <summary>Gets whether the next turn stays in the current conversation.</summary>
    public bool IsHandoff { get; private set => Set(ref field, value); }

    /// <summary>Gets whether the selected account can use its own native session.</summary>
    public bool UsesNative => _resume.Length > 0;

    /// <summary>Gets or sets explicit shared memory consent for this follow-up.</summary>
    public bool SharedMemory
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            if (!value)
            {
                AllowCloudMemory = false;
            }

            RefreshRoute();
        }
    }

    /// <summary>Gets or sets explicit consent for cloud memory recall.</summary>
    public bool AllowCloudMemory
    {
        get;
        set
        {
            if (Set(ref field, SharedMemory && value))
            {
                RefreshRoute();
            }
        }
    }

    /// <summary>Gets the delivery route shown before submission.</summary>
    public string Route => UsesNative
        ? "Resume the original account’s session. Only the next prompt is sent."
        : "Start a new session with the reviewed history. The original provider session stays separate.";

    /// <summary>Gets or sets whether the branch form is shown.</summary>
    public bool IsOpen { get; set => Set(ref field, value); }

    /// <summary>Gets the available turns.</summary>
    public BranchTurn[] Turns { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the selected turn.</summary>
    public BranchTurn? Turn
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            _history = value is null ? string.Empty : thread.CreateBranchHistory(value.TaskId);
            RefreshPreview();
        }
    }

    /// <summary>Gets the exact context captured before the independent task starts.</summary>
    public string Preview { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the amount of context that will be sent.</summary>
    public string Budget => $"{Preview.Length:N0} / {ConversationContext.MaxHistory:N0} characters";

    /// <summary>Gets or sets the operator's summary of earlier work.</summary>
    public string Summary
    {
        get;
        set
        {
            if (Set(ref field, value.Length <= SummaryLimit ? value : value[..SummaryLimit]))
            {
                RefreshPreview();
            }
        }
    } = string.Empty;

    /// <summary>Gets whether a reviewed reference can be removed.</summary>
    public bool HasReference => _reference.Length > 0;

    /// <summary>Gets the available provider profiles on opening the form.</summary>
    public NodeViewModel[] Destinations { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets an explicit destination instead of ranked takeover.</summary>
    public NodeViewModel? Destination
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Models = value?.Models ?? [];
            SelectedModel = value?.Model;
            RefreshRoute();
            Raise(nameof(HasDestination));
        }
    }

    /// <summary>Gets whether the provider is pinned for this branch.</summary>
    public bool HasDestination => Destination is not null;

    /// <summary>Gets models advertised by the selected provider.</summary>
    public Choice[] Models { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the model override for this task only.</summary>
    public Choice? SelectedModel { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the independent prompt.</summary>
    public string Prompt { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets whether to create a separate worktree.</summary>
    public bool UsesWorktree { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the absolute target path on the leading host.</summary>
    public string Target { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether the source has project files.</summary>
    public bool HasProject => thread.Project is not null;

    /// <summary>Gets the host where an experimental folder will be created.</summary>
    public string WorktreeHost { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether this conversation has a source link.</summary>
    public bool HasOrigin => thread.Origin is not null;

    /// <summary>Gets the source link label.</summary>
    public string OriginText => thread.Origin is { } origin ? $"Branched from {origin.Title}" : string.Empty;

    /// <summary>Gets the visible experiment folder.</summary>
    public string Folder => thread.Origin?.TargetFolder ?? string.Empty;

    /// <summary>Gets whether the experiment has a worktree.</summary>
    public bool HasWorktree => Folder.Length > 0;

    /// <summary>Gets whether an operation is in flight.</summary>
    public bool IsBusy { get; private set => Set(ref field, value); }

    /// <summary>Gets the result or failure in words.</summary>
    public string Message { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the eligible provider profiles for this project.</summary>
    internal Func<NodeViewModel[]>? ListDestinations { get; set; }

    /// <summary>Gets the host displayed when the user opened the form.</summary>
    internal Guid TargetHostId { get; private set; } = thread.HostId;

    /// <summary>Gets or sets how to start an independent task.</summary>
    internal Func<BranchTurn, string, bool, string, Task<string>>? Start { get; set; }

    /// <summary>Gets or sets the action for an explicit in-place follow-up.</summary>
    internal Func<string, string, string>? Continue { get; set; }

    /// <summary>Gets or sets how to visit the source.</summary>
    internal Action? Visit { get; set; }

    /// <summary>Gets or sets how to remove an unchanged worktree.</summary>
    internal Func<Task<string>>? Cleanup { get; set; }

    /// <summary>Opens a fresh choice of retained turns.</summary>
    /// <param name="handoff">Whether to continue the latest turn in place.</param>
    internal void Open(bool handoff = false)
    {
        IsHandoff = handoff;
        AllowCloudMemory = false;
        SharedMemory = !handoff || thread.SharedMemory;
        UsesWorktree = false;
        _resume = string.Empty;
        Raise(nameof(UsesNative));
        Raise(nameof(Route));
        Summary = string.Empty;
        RemoveReference();
        Destination = null;
        Destinations = ListDestinations?.Invoke() ?? [];
        Turn = null;
        Turns = thread.ListBranchTurns();
        Turn = Turns.Length > 0 ? Turns[^1] : null;
        TargetHostId = thread.HostId;
        WorktreeHost = $"Worktree on the source host {thread.Main.Node}";
        Message = string.Empty;
        IsOpen = true;
    }

    /// <summary>Includes an immutable snapshot in the preview only.</summary>
    /// <param name="path">The selected text file.</param>
    internal void AttachReference(string path)
    {
        try
        {
            var snapshot = TextReference.Read(path);
            if (MemoryCore.ContainsSecret(snapshot))
            {
                Message = "This file appears to contain a credential. The existing preview is unchanged.";
                return;
            }

            _reference = snapshot;
            Message = string.Empty;
            RefreshPreview();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            Message = error.Message;
        }
    }

    /// <summary>Discards the attachment without modifying the source.</summary>
    internal void RemoveReference()
    {
        _reference = string.Empty;
        RefreshPreview();
    }

    /// <summary>Validates and starts a branch without modifying the source.</summary>
    /// <returns>The operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task StartAsync() => RunAsync(async () =>
    {
        if (Turn is null || string.IsNullOrWhiteSpace(Prompt))
        {
            return "Select a turn and write a new prompt.";
        }

        if (MemoryCore.ContainsSecret(Summary) || MemoryCore.ContainsSecret(Prompt))
        {
            return "Remove credentials from the summary and prompt before sending.";
        }

        if (IsHandoff)
        {
            return ContinueConversation();
        }

        if (UsesWorktree && (!HasProject || string.IsNullOrWhiteSpace(Target)))
        {
            return "Choose an absolute new folder on the leading host for the worktree.";
        }

        return Start is null ? "This conversation is not connected to a master." : await Start(Turn, Prompt.Trim(), UsesWorktree, Target.Trim());
    });

    /// <summary>Requests cleanup. The master checks activity again before removing files.</summary>
    /// <returns>The operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CleanupAsync() => RunAsync(() => Cleanup?.Invoke() ?? Task.FromResult("This conversation is not connected to a master."));

    /// <summary>Recomputes the delivery method whenever the selected account or consent changes.</summary>
    private void RefreshRoute()
    {
        _resume = NativeSession();
        Raise(nameof(UsesNative));
        Raise(nameof(Route));
    }

    /// <summary>Resolves a provider session only against its original installation.</summary>
    /// <returns>The session or an empty value for a portable handoff.</returns>
    private string NativeSession() =>
        IsHandoff && (thread.SharedMemory, thread.AllowCloudMemory) == (SharedMemory, AllowCloudMemory)
            && Destination is { } node && thread.HostId == node.HostId && thread.Leader?.IsSameNode(node.ToProfile()) == true
            ? thread.Session
            : string.Empty;

    /// <summary>Rechecks the frozen handoff before starting an in-place follow-up.</summary>
    /// <returns>Guidance on failure, otherwise an empty string.</returns>
    private string ContinueConversation()
    {
        if (Destination is null || Continue is null)
        {
            return "Choose a ready orchestrator in this project.";
        }

        if (thread.IsActive || thread.Queue.HasItems || thread.Approvals.Count > 0)
        {
            return "Finish the current turn and queued work before switching providers.";
        }

        if (SourceChanged())
        {
            return "The source changed. Reopen Switch provider to review the latest turn.";
        }

        var result = Continue(Prompt.Trim(), _resume);
        if (result.Length == 0)
        {
            IsOpen = false;
            Prompt = string.Empty;
            Summary = string.Empty;
            RemoveReference();
        }

        return result;
    }

    /// <summary>Checks that the latest turn still matches the review.</summary>
    /// <returns>Whether the handoff needs a new preview.</returns>
    private bool SourceChanged() =>
        Turn?.TaskId != thread.TaskId || NativeSession() != _resume || thread.CreateHistory() != _history;

    /// <summary>Reserves the summary and file budget before truncating the earlier transcript.</summary>
    private void RefreshPreview()
    {
        var summary = string.IsNullOrWhiteSpace(Summary) ? string.Empty : $"Summary\n{ConversationContext.SafeHistory(Summary)}\n\n";
        var attachment = HasReference ? $"\n\n{_reference}" : string.Empty;
        var budget = ConversationContext.MaxHistory - summary.Length - attachment.Length;
        Preview = summary + ConversationContext.LimitHistory(_history, budget) + attachment;
        Raise(nameof(Budget));
        Raise(nameof(HasReference));
    }

    /// <summary>Runs one operation and leaves errors visible.</summary>
    /// <param name="operation">The requested work.</param>
    /// <returns>The operation.</returns>
    private async Task RunAsync(Func<Task<string>> operation)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            Message = await operation();
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            Message = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
