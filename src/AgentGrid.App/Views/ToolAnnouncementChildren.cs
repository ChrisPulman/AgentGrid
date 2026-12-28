// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;

namespace AgentGrid.App.Views;

/// <summary>Observes native child tools without reading their arguments or output.</summary>
internal sealed class ToolAnnouncementChildren : IDisposable
{
    /// <summary>The provider-native children.</summary>
    private readonly ObservableCollection<NativeChildViewModel> _children;

    /// <summary>Receives tool activity.</summary>
    private readonly Action _announce;

    /// <summary>The last observed tool transcript of each child.</summary>
    private readonly Dictionary<NativeChildViewModel, string> _tools = [];

    /// <summary>Initializes a new instance of the <see cref="ToolAnnouncementChildren"/> class.</summary>
    /// <param name="children">The observed children.</param>
    /// <param name="announce">Receives content-free activity.</param>
    internal ToolAnnouncementChildren(ObservableCollection<NativeChildViewModel> children, Action announce)
    {
        _children = children;
        _announce = announce;
        Synchronize(false);
        children.CollectionChanged += OnChildrenChanged;
    }

    /// <summary>Releases child and collection subscriptions.</summary>
    public void Dispose()
    {
        _children.CollectionChanged -= OnChildrenChanged;
        foreach (var child in _tools.Keys)
        {
            child.PropertyChanged -= OnChildChanged;
        }

        _tools.Clear();
    }

    /// <summary>Observes new children and releases removed children.</summary>
    /// <param name="sender">The collection.</param>
    /// <param name="args">The change.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnChildrenChanged(object? sender, NotifyCollectionChangedEventArgs args) => Synchronize(args.Action == NotifyCollectionChangedAction.Add);

    /// <summary>Reconciles subscriptions while silently seeding restored children.</summary>
    /// <param name="announceNew">Whether populated additions should be announced.</param>
    private void Synchronize(bool announceNew)
    {
        var removed = new List<NativeChildViewModel>();
        foreach (var child in _tools.Keys)
        {
            if (_children.Contains(child))
            {
                continue;
            }

            child.PropertyChanged -= OnChildChanged;
            removed.Add(child);
        }

        foreach (var child in removed)
        {
            _ = _tools.Remove(child);
        }

        foreach (var child in _children)
        {
            if (!_tools.TryAdd(child, child.Tools))
            {
                continue;
            }

            child.PropertyChanged += OnChildChanged;
            if (announceNew && child.Tools.Length > 0)
            {
                _announce();
            }
        }
    }

    /// <summary>Announces tool changes once and ignores every other child property.</summary>
    /// <param name="sender">The child.</param>
    /// <param name="args">The changed property.</param>
    private void OnChildChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(NativeChildViewModel.Tools) || sender is not NativeChildViewModel child || !_tools.TryGetValue(child, out var previous))
        {
            return;
        }

        _tools[child] = child.Tools;
        if (child.Tools.Length > 0 && child.Tools != previous)
        {
            _announce();
        }
    }
}
