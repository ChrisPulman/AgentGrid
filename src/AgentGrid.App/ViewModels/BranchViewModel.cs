// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.App.ViewModels;

/// <summary>Collects an explicit branch request and keeps failures editable.</summary>
/// <param name="thread">The source conversation.</param>
internal sealed class BranchViewModel(ThreadViewModel thread) : ViewModel
{
    /// <summary>Gets or sets whether the branch form is shown.</summary>
    public bool IsOpen { get; set => Set(ref field, value); }

    /// <summary>Gets the available turns.</summary>
    public BranchTurn[] Turns { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the selected turn.</summary>
    public BranchTurn? Turn { get; set => Set(ref field, value); }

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

    /// <summary>Gets the host displayed when the user opened the form.</summary>
    internal Guid TargetHostId { get; private set; } = thread.HostId;

    /// <summary>Gets or sets how to start an independent task.</summary>
    internal Func<BranchTurn, string, bool, string, Task<string>>? Start { get; set; }

    /// <summary>Gets or sets how to visit the source.</summary>
    internal Action? Visit { get; set; }

    /// <summary>Gets or sets how to remove an unchanged worktree.</summary>
    internal Func<Task<string>>? Cleanup { get; set; }

    /// <summary>Opens a fresh choice of retained turns.</summary>
    internal void Open()
    {
        Turns = thread.ListBranchTurns();
        Turn = Turns.Length > 0 ? Turns[^1] : null;
        TargetHostId = thread.HostId;
        WorktreeHost = $"Worktree on the source host {thread.Main.Node}";
        Message = string.Empty;
        IsOpen = true;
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
