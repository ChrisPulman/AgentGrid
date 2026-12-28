// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace AgentGrid.App.Views;

/// <summary>Reviews project checkouts and explicit worktree operations.</summary>
internal sealed partial class WorktreeWindow : Window
{
    /// <summary>The operation model for the modal lifetime.</summary>
    private readonly WorktreeManager _model;

    /// <summary>The explicit actions offered by the buttons.</summary>
    private readonly Dictionary<string, Action> _actions;

    /// <summary>Whether navigation has requested closing after an outstanding operation.</summary>
    private bool _openRequested;

    /// <summary>Initializes a new instance of the <see cref="WorktreeWindow"/> class.</summary>
    /// <param name="model">The worktree manager.</param>
    internal WorktreeWindow(WorktreeManager model)
    {
        InitializeComponent();
        _model = model;
        DataContext = model;
        _actions = new()
        {
            ["create"] = model.Create,
            ["import"] = model.Import,
            ["open"] = model.Open,
            ["archive"] = model.Archive,
            ["remove"] = model.Remove,
            ["save"] = model.SaveOptions,
            ["setup"] = model.RunSetup,
            ["teardown"] = model.RunTeardown,
            ["script"] = model.RunScript,
            ["cancel"] = model.Cancel,
        };
        model.WatchHost();
        model.Opened += OnOpened;
        model.PropertyChanged += OnModelChanged;
        Closing += OnClosing;
        Closed += OnClosed;
    }

    /// <summary>Chooses an existing checkout or a parent for a new folder.</summary>
    /// <param name="sender">The browse button.</param>
    /// <param name="args">The click.</param>
    internal async void OnBrowse(object? sender, RoutedEventArgs args)
    {
        try
        {
            var parent = Path.GetDirectoryName(_model.Root) ?? _model.Root;
            var start = await StorageProvider.TryGetFolderFromPathAsync(parent);
            var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = "Choose a checkout or parent folder", SuggestedStartLocation = start });
            if (folders is [var folder] && folder.TryGetLocalPath() is { } path)
            {
                _model.Target = path;
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _model.Confirm.Tell("Cannot browse for a folder", error.Message);
        }
    }

    /// <summary>Invokes only the action explicitly selected by the user.</summary>
    /// <param name="sender">The action button.</param>
    /// <param name="args">The click.</param>
    internal void OnAction(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string name } || !_actions.TryGetValue(name, out var action))
        {
            return;
        }

        action();
    }

    /// <summary>Closes the modal after its current operation has finished.</summary>
    /// <param name="sender">The close button.</param>
    /// <param name="args">The click.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnClose(object? sender, RoutedEventArgs args) => Close();

    /// <summary>Reads the selected checkout's details without changing its files.</summary>
    /// <param name="sender">The inspect button.</param>
    /// <param name="args">The click.</param>
    internal async void OnInspect(object? sender, RoutedEventArgs args)
    {
        if (_model.Busy)
        {
            return;
        }

        await _model.InspectAsync();
    }

    /// <summary>Closes after the selected checkout is opened.</summary>
    /// <param name="sender">The manager.</param>
    /// <param name="args">The open notification.</param>
    private void OnOpened(object? sender, EventArgs args)
    {
        _openRequested = true;
        if (_model.Busy)
        {
            return;
        }

        Close();
    }

    /// <summary>Completes deferred navigation once an operation has finished.</summary>
    /// <param name="sender">The model.</param>
    /// <param name="args">The property notification.</param>
    private void OnModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_openRequested && args.PropertyName == nameof(WorktreeManager.Busy) && !_model.Busy)
        {
            Close();
        }
    }

    /// <summary>Keeps the operation and its Cancel action visible until work has stopped.</summary>
    /// <param name="sender">The window.</param>
    /// <param name="args">The closing event.</param>
    private void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (_model.Busy)
        {
            args.Cancel = true;
        }
    }

    /// <summary>Releases model subscriptions when the modal closes.</summary>
    /// <param name="sender">The window.</param>
    /// <param name="args">The closed notification.</param>
    private void OnClosed(object? sender, EventArgs args)
    {
        _model.StopWatchingHost();
        _model.Opened -= OnOpened;
        _model.PropertyChanged -= OnModelChanged;
    }
}
