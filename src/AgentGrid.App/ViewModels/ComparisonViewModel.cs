// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Memory;

namespace AgentGrid.App.ViewModels;

/// <summary>Chooses independent alternatives and restores their most recent comparison.</summary>
/// <param name="source">The conversation owning the comparison.</param>
internal sealed class ComparisonViewModel(ThreadViewModel source) : ViewModel
{
    /// <summary>Gets whether the comparison is expanded.</summary>
    public bool IsOpen { get; private set => Set(ref field, value); }

    /// <summary>Gets whether the Master is dispatching candidates.</summary>
    public bool IsBusy { get; private set => Set(ref field, value); }

    /// <summary>Gets whether results are available.</summary>
    public bool HasRun { get; private set => Set(ref field, value); }

    /// <summary>Gets or sets the request sent to each selected agent.</summary>
    public string Prompt { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets feedback for this comparison.</summary>
    public string Message { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets selectable agents or retained results.</summary>
    public CandidateViewModel[] Candidates { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the connected Master.</summary>
    internal MainViewModel? Owner { get; set; }

    /// <summary>Shows or hides the comparison without discarding a draft.</summary>
    internal void Toggle()
    {
        IsOpen = !IsOpen;
        if (!IsOpen || HasRun || Owner is null)
        {
            return;
        }

        var retained = Candidates.Length == 0 ? Owner.FindComparison(source) : [];
        if (retained.Length > 0)
        {
            Candidates = retained;
            Prompt = retained[0].Thread!.Prompt;
            HasRun = true;
            Message = "Refresh each candidate to review its current files.";
            return;
        }

        var previous = Candidates;
        NewComparison();
        foreach (var item in Candidates)
        {
            item.Selected = Array.Exists(previous, old => old.Selected && old.Profile == item.Profile);
        }
    }

    /// <summary>Returns to selection without deleting any files or tasks.</summary>
    internal void NewComparison()
    {
        if (IsBusy || Array.Exists(Candidates, static item => item.IsBusy))
        {
            return;
        }

        foreach (var candidate in Candidates)
        {
            candidate.Detach();
        }

        HasRun = false;
        Candidates = Owner?.ListCandidates(source) ?? [];
        Message = Candidates.Length < 2 ? "Choose a Git project with at least two ready local orchestrators on its leading computer." : string.Empty;
    }

    /// <summary>Dispatches only the explicitly chosen profiles.</summary>
    /// <returns>The dispatch operation.</returns>
    internal async Task StartAsync()
    {
        if (IsBusy || HasRun || Owner is null)
        {
            return;
        }

        var selected = Array.FindAll(Candidates, static item => item.Selected);
        if (selected.Length < 2 || string.IsNullOrWhiteSpace(Prompt))
        {
            Message = "Choose at least two agents and enter a prompt.";
            return;
        }

        if (MemoryCore.ContainsSecret(Prompt))
        {
            Message = "Remove credentials from the comparison prompt before sending.";
            return;
        }

        IsBusy = true;
        try
        {
            Message = "Preparing isolated worktrees…";
            var result = await Owner.CompareAsync(source, selected, Prompt.Trim());
            Message = result;
            if (Array.Exists(selected, static item => item.HasThread || item.Folder.Length > 0))
            {
                Candidates = selected;
                HasRun = true;
            }
        }
        catch (IOException exception)
        {
            Message = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
