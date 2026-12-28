// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace AgentGrid.App.Views;

/// <summary>Offers keyboard accessible independent conversation experiments.</summary>
internal sealed partial class BranchView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="BranchView"/> class.</summary>
    public BranchView()
    {
        InitializeComponent();
        BranchConversation.Click += OnOpen;
        SwitchProvider.Click += OnOpen;
        CompareAgents.Click += OnOpen;
        ContinueProvider.Click += OnStart;
        VisitSource.Click += OnVisit;
        CleanupWorktree.Click += OnCleanup;
        StartBranch.Click += OnStart;
        CancelBranch.Click += OnCancel;
    }

    /// <summary>Selects a reference without starting the task.</summary>
    /// <param name="sender">The file button.</param>
    /// <param name="args">The click.</param>
    internal async void OnAttachReference(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not BranchViewModel model || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        var files = await storage.OpenFilePickerAsync(new() { Title = "Include a text reference", AllowMultiple = false });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path && model.IsOpen && DataContext == model)
        {
            model.AttachReference(path);
        }
    }

    /// <summary>Removes the file before sending.</summary>
    /// <param name="sender">The remove button.</param>
    /// <param name="args">The click.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnRemoveReference(object? sender, RoutedEventArgs args) => (DataContext as BranchViewModel)?.RemoveReference();

    /// <summary>Shows the source turns.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    private void OnOpen(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not BranchViewModel model)
        {
            return;
        }

        if (sender == CompareAgents)
        {
            model.IsOpen = false;
            model.Comparison.Toggle();
            return;
        }

        if (model.Comparison.IsOpen)
        {
            model.Comparison.Toggle();
        }

        model.Open(sender == SwitchProvider);
        HandoffPreview.IsExpanded = false;
        Avalonia.Automation.AutomationProperties.SetName(BranchPrompt, model.IsHandoff ? "Next prompt" : "Independent branch prompt");
        HandoffAgent.PlaceholderText = model.IsHandoff ? "Choose a provider and account" : "Use ranked orchestrators";
        UpdateLayout();
        _ = (model.IsHandoff ? HandoffAgent : SourceTurn).Focus();
    }

    /// <summary>Starts the requested experiment.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    private async void OnStart(object? sender, RoutedEventArgs args)
    {
        if (DataContext is BranchViewModel model)
        {
            await model.StartAsync();
        }
    }

    /// <summary>Closes the editable form.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    private void OnCancel(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not BranchViewModel model)
        {
            return;
        }

        model.IsOpen = false;
        _ = (model.IsHandoff ? SwitchProvider : BranchConversation).Focus();
    }

    /// <summary>Visits the source conversation.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnVisit(object? sender, RoutedEventArgs args) => (DataContext as BranchViewModel)?.Visit?.Invoke();

    /// <summary>Removes an unchanged worktree.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    private async void OnCleanup(object? sender, RoutedEventArgs args)
    {
        if (DataContext is BranchViewModel model)
        {
            await model.CleanupAsync();
        }
    }
}
