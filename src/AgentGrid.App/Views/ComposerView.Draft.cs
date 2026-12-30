// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using AgentGrid.App.ViewModels;

namespace AgentGrid.App.Views;

/// <summary>Tracks draft ownership for transient prompt suggestions.</summary>
internal sealed partial class ComposerView
{
    /// <summary>The model objects that identify the active draft.</summary>
    private readonly List<INotifyPropertyChanged> _draftSources = [];

    /// <summary>The currently observed project, thread, and worker scope.</summary>
    private (object? Project, object? Thread, object? Lane) _draftScope;

    /// <summary>Resets suggestions when the editor changes context.</summary>
    private void InitializeDraft()
    {
        DataContextChanged += (_, _) => ObserveDraftContext();
        AttachedToVisualTree += (_, _) => ObserveDraftContext();
        DetachedFromVisualTree += (_, _) =>
        {
            UnobserveDraftContext();
            CloseMentions();
        };
        ObserveDraftContext();
    }

    /// <summary>Stops observing the previous composer before following a new scope.</summary>
    private void ObserveDraftContext()
    {
        UnobserveDraftContext();
        CloseMentions();
        if (DataContext is not MainViewModel main)
        {
            _draftScope = default;
            return;
        }

        _draftScope = (main.Projects.Selected, main.Selected, main.Selected?.SelectedLane);
        Observe(main);
        Observe(main.Projects);
        if (main.Selected is { } thread)
        {
            Observe(thread);
        }

        void Observe(INotifyPropertyChanged source)
        {
            _draftSources.Add(source);
            source.PropertyChanged += OnDraftScopeChanged;
        }
    }

    /// <summary>Removes subscriptions when the view leaves its context.</summary>
    private void UnobserveDraftContext()
    {
        foreach (var source in _draftSources)
        {
            source.PropertyChanged -= OnDraftScopeChanged;
        }

        _draftSources.Clear();
    }

    /// <summary>Resets transient state after changing project, thread, or worker.</summary>
    /// <param name="sender">The model whose selection changed.</param>
    /// <param name="args">The changed property.</param>
    private void OnDraftScopeChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (DataContext is not MainViewModel main
            || _draftScope == (main.Projects.Selected, main.Selected, main.Selected?.SelectedLane))
        {
            return;
        }

        DismissVoice();
        ObserveDraftContext();
    }
}
