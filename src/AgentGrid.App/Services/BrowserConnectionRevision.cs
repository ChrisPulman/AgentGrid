// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using AgentGrid.App.ViewModels;

namespace AgentGrid.App.Services;

/// <summary>Changes the browser revision on every node disconnect or reconnect.</summary>
internal sealed class BrowserConnectionRevision
{
    /// <summary>Initializes a new instance of the <see cref="BrowserConnectionRevision"/> class.</summary>
    /// <param name="host">The observed host. The observation has that host's lifetime and holds no credentials.</param>
    internal BrowserConnectionRevision(INotifyPropertyChanged host) => host.PropertyChanged += OnChanged;

    /// <summary>Gets the connection generation.</summary>
    internal long Value { get; private set; }

    /// <summary>Invalidates snapshots even when a reconnect preserves the task and approval identifiers.</summary>
    /// <param name="sender">The observed host.</param>
    /// <param name="change">The changed property.</param>
    private void OnChanged(object? sender, PropertyChangedEventArgs change)
    {
        if (change.PropertyName == nameof(HostViewModel.IsOnline))
        {
            Value++;
        }
    }
}
