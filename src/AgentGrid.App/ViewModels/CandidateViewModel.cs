// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Tracks a single isolated alternative from selection through approval.</summary>
/// <param name="owner">The connected Master.</param>
/// <param name="name">The selected installation and model.</param>
/// <param name="profile">The immutable selection, absent for restored tasks.</param>
internal sealed class CandidateViewModel(MainViewModel owner, string name, NodeProfile? profile) : ViewModel
{
    /// <summary>The exact tree the user has reviewed.</summary>
    private string _tree = string.Empty;

    /// <summary>Gets the agent label.</summary>
    public string Name { get; } = name;

    /// <summary>Gets or sets whether this agent should receive a task.</summary>
    public bool Selected { get; set => Set(ref field, value); }

    /// <summary>Gets whether the task was delivered.</summary>
    public bool HasThread => Thread is not null;

    /// <summary>Gets the current phase.</summary>
    public string Status => Thread?.Main.PhaseText ?? "Not started";

    /// <summary>Gets the live usage summary.</summary>
    public string Usage => Thread?.Main.TaskUsageSummary ?? string.Empty;

    /// <summary>Gets the separate checkout.</summary>
    public string Folder { get; internal set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the result of the last operation.</summary>
    public string Message { get; internal set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the last complete preview.</summary>
    public string Diff { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets verification evidence for this candidate.</summary>
    public string Verification { get; private set => Set(ref field, value); } = "Refresh after the task finishes to check the diff.";

    /// <summary>Gets whether a project operation is running.</summary>
    public bool IsBusy { get; private set => Set(ref field, value); }

    /// <summary>Gets whether a complete, nonempty preview can be approved.</summary>
    public bool CanApply => !IsBusy && Thread is { IsActive: false } && _tree.Length > 0 && Diff.Length > 0;

    /// <summary>Gets the immutable selection.</summary>
    internal NodeProfile? Profile { get; } = profile;

    /// <summary>Gets the candidate conversation.</summary>
    internal ThreadViewModel? Thread { get; private set; }

    /// <summary>Gets whether review is available.</summary>
    private bool CanReview => !IsBusy && HasThread;

    /// <summary>Watches a newly dispatched or restored task.</summary>
    /// <param name="thread">The candidate task.</param>
    internal void Attach(ThreadViewModel thread)
    {
        Thread = thread;
        Folder = thread.Origin!.TargetFolder;
        thread.Main.PropertyChanged += OnProgress;
    }

    /// <summary>Stops observing an older comparison.</summary>
    internal void Detach()
    {
        if (Thread is { } thread)
        {
            thread.Main.PropertyChanged -= OnProgress;
        }
    }

    /// <summary>Opens the independent task and its cleanup controls.</summary>
    internal void Visit()
    {
        if (Thread is { } thread)
        {
            owner.Open(thread);
        }
    }

    /// <summary>Reads the current candidate tree.</summary>
    /// <returns>The review operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RefreshAsync() => RunAsync(false);

    /// <summary>Stages the explicitly approved tree.</summary>
    /// <returns>The approval operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ApplyAsync() => CanApply ? RunAsync(true) : Task.CompletedTask;

    /// <summary>Invalidates a previous approval when more work starts.</summary>
    /// <param name="sender">The observed lane.</param>
    /// <param name="args">The changed property.</param>
    private void OnProgress(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LaneViewModel.TaskUsageSummary))
        {
            Raise(nameof(Usage));
        }
        else if (args.PropertyName is nameof(LaneViewModel.PhaseText) or nameof(LaneViewModel.Phase))
        {
            if (Thread is { IsActive: true })
            {
                _tree = string.Empty;
            }

            Raise(nameof(Status));
            Raise(nameof(CanApply));
        }
    }

    /// <summary>Refreshes or applies a preview and clears approval on failure.</summary>
    /// <param name="apply">Whether to stage the reviewed changes.</param>
    /// <returns>The project operation.</returns>
    private async Task RunAsync(bool apply)
    {
        if (!CanReview)
        {
            return;
        }

        var thread = Thread!;
        IsBusy = true;
        var reviewed = _tree;
        _tree = string.Empty;
        Raise(nameof(CanApply));
        try
        {
            var answer = await owner.ReviewCandidateAsync(thread, apply ? reviewed : string.Empty);
            if (answer.Problem.Length > 0 || answer.CandidateTree.Length == 0)
            {
                Message = answer.Problem.Length > 0 ? answer.Problem : "The host did not confirm this operation.";
                return;
            }

            if (apply)
            {
                Message = answer.CandidateTree == reviewed ? answer.Text : "Check the source checkout before retrying.";
                return;
            }

            ShowPreview(answer, thread);
        }
        catch (IOException exception)
        {
            Message = $"Check the retained worktree before retrying. {exception.Message}";
        }
        finally
        {
            IsBusy = false;
            Raise(nameof(CanApply));
        }
    }

    /// <summary>Shows verification and the candidate diff even when staging is unavailable.</summary>
    /// <param name="answer">The reviewed project state.</param>
    /// <param name="thread">The original task.</param>
    private void ShowPreview(ProjectAnswer answer, ThreadViewModel thread)
    {
        Diff = answer.Text;
        _tree = answer.StagingProblem.Length == 0 ? answer.CandidateTree : string.Empty;
        var report = thread.Main.GetAnswer();
        Verification = report.Length > 0 ? $"{answer.Verification}\nAgent report\n{report}" : answer.Verification;
        Message = Diff.Length == 0 ? "No changes from the starting revision." : answer.StagingProblem;
    }
}
