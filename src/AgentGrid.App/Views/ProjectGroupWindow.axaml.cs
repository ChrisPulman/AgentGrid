// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Coordinates explicit operations across a saved group of project roots.</summary>
internal sealed partial class ProjectGroupWindow : Window
{
    /// <summary>The group editor and operation state.</summary>
    private readonly ProjectGroupManager _model;

    /// <summary>The explicit group actions.</summary>
    private readonly Dictionary<string, Action> _actions;

    /// <summary>Initializes a new instance of the <see cref="ProjectGroupWindow"/> class.</summary>
    /// <param name="model">The project group manager.</param>
    internal ProjectGroupWindow(ProjectGroupManager model)
    {
        InitializeComponent();
        _model = model;
        DataContext = model;
        _actions = new()
        {
            ["new"] = model.NewGroup,
            ["save"] = model.Save,
            ["remove"] = model.Remove,
            ["refresh"] = model.Refresh,
            ["align"] = model.Align,
            ["begin"] = model.Begin,
            ["seal"] = model.Seal,
            ["cancel"] = model.Cancel,
        };
        Closing += OnClosing;
    }

    /// <summary>Runs the selected group action while preserving the busy guard.</summary>
    /// <param name="sender">The action button.</param>
    /// <param name="args">The click event.</param>
    internal void OnAction(object? sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: string name } && (!_model.Busy || name == "cancel") && _actions.TryGetValue(name, out var action))
        {
            action();
        }
    }

    /// <summary>Runs an explicit action for the root represented by the button.</summary>
    /// <param name="sender">The root action button.</param>
    /// <param name="args">The click event.</param>
    internal void OnRootAction(object? sender, RoutedEventArgs args)
    {
        if (_model.Busy || sender is not Button { DataContext: GroupRoot root, Tag: string name })
        {
            return;
        }

        switch (name)
        {
            case "open":
            {
                if (_model.Open(root))
                {
                    Close();
                }

                break;
            }

            case "retry":
            {
                _model.Retry(root);
                break;
            }

            case "restore":
            {
                _model.Restore(root);
                break;
            }
        }
    }

    /// <summary>Reviews a root's file before attaching it to the current prompt.</summary>
    /// <param name="sender">The reference button.</param>
    /// <param name="args">The click event.</param>
    internal async void OnReference(object? sender, RoutedEventArgs args)
    {
        if (_model.Busy || sender is not Button { DataContext: GroupRoot root })
        {
            return;
        }

        try
        {
            var (place, link) = _model.ReferenceSource(root);
            if (await new ReferencePicker(place, link).ShowDialog<ProjectReference?>(this) is { } reference && !_model.Busy)
            {
                _model.Attach(root, reference);
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _model.Confirm.Tell("Cannot add a reference", error.Message);
        }
    }

    /// <summary>Closes the group editor when no operation is running.</summary>
    /// <param name="sender">The close button.</param>
    /// <param name="args">The click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnClose(object? sender, RoutedEventArgs args) => Close();

    /// <summary>Keeps cancellation available until the current operation finishes.</summary>
    /// <param name="sender">The window.</param>
    /// <param name="args">The closing event.</param>
    private void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (_model.Busy)
        {
            args.Cancel = true;
        }
    }
}
