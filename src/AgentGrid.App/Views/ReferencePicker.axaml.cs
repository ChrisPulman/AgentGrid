// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Core.Client;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Lets the user search and review a file from the selected project host.</summary>
internal sealed partial class ReferencePicker : Window
{
    /// <summary>The files and preview shown by this dialog.</summary>
    private readonly ReferencePickerViewModel _model;

    /// <summary>Initializes a new instance of the <see cref="ReferencePicker"/> class.</summary>
    /// <param name="place">The selected host's project folder.</param>
    /// <param name="link">The selected host connection.</param>
    public ReferencePicker(PlaceViewModel place, NodeLink link)
        : this(new ReferencePickerViewModel(place, link))
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ReferencePicker"/> class.</summary>
    /// <param name="model">The files and preview.</param>
    internal ReferencePicker(ReferencePickerViewModel model)
    {
        InitializeComponent();
        _model = model;
        DataContext = model;
        Opened += (_, _) => _ = InitializeAsync();
        AddReference.Click += (_, _) => _ = AddAsync();
        CancelReference.Click += (_, _) => Close();
        FileList.DoubleTapped += (_, _) => _ = _model.LoadAsync();
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>Shows the first files and focuses the search box.</summary>
    /// <returns>The initial search.</returns>
    private async Task InitializeAsync()
    {
        await _model.SearchAsync();
        _ = SearchBox.Focus();
    }

    /// <summary>Confirms that the reviewed file still matches its source.</summary>
    /// <returns>The confirmation check.</returns>
    private async Task AddAsync()
    {
        if (await _model.ConfirmAsync() is { } reference && IsVisible)
        {
            Close(reference);
        }
    }

    /// <summary>Provides keyboard access to search, file opening and confirmation.</summary>
    /// <param name="sender">The dialog.</param>
    /// <param name="args">The key.</param>
    private void OnKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Escape)
        {
            args.Handled = true;
            Close();
            return;
        }

        if (args.Key == Key.Down && SearchBox.IsKeyboardFocusWithin && _model.Entries.Length > 0)
        {
            args.Handled = true;
            FileList.SelectedIndex = 0;
            FileList.ScrollIntoView(0);
            FileList.UpdateLayout();
            _ = FileList.ContainerFromIndex(0)?.Focus();
            return;
        }

        if (args.Key != Key.Enter || _model.IsBusy)
        {
            return;
        }

        HandleEnter(args);
    }

    /// <summary>Searches, previews or confirms depending on focus.</summary>
    /// <param name="args">The Enter key event.</param>
    private void HandleEnter(KeyEventArgs args)
    {
        if ((args.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
        {
            args.Handled = true;
            _ = AddAsync();
        }
        else if (SearchBox.IsKeyboardFocusWithin)
        {
            args.Handled = true;
            _ = _model.SearchAsync();
        }
        else if (FileList.IsKeyboardFocusWithin)
        {
            args.Handled = true;
            _ = _model.LoadAsync();
        }
    }
}
