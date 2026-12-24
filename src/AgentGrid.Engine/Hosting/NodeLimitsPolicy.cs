// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Settings;
using ReactiveUI.Primitives.Signals;

namespace AgentGrid.Engine.Hosting;

/// <summary>Combines the owner's limits with those a master chose. The stricter value always wins.</summary>
internal sealed class NodeLimitsPolicy : IDisposable
{
    /// <summary>The node's folder.</summary>
    private readonly NodeStore _store;

    /// <summary>The limits in force.</summary>
    private readonly StateSignal<NodeLimits> _current;

    /// <summary>The owner's limits.</summary>
    private NodeLimits _owner;

    /// <summary>Initializes a new instance of the <see cref="NodeLimitsPolicy"/> class.</summary>
    /// <param name="store">The node's folder.</param>
    /// <param name="owner">The owner's limits.</param>
    public NodeLimitsPolicy(NodeStore store, NodeLimits owner)
    {
        _store = store;
        _owner = owner;
        _current = new(owner.Tighten(store.LoadMasterLimits() ?? owner));
    }

    /// <summary>Gets the limits in force.</summary>
    public StateSignal<NodeLimits> Current => _current;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => _current.Dispose();

    /// <summary>Applies a master's choice without touching the owner's settings.</summary>
    /// <param name="limits">The limits.</param>
    internal void Apply(NodeLimits limits)
    {
        _store.SaveMasterLimits(limits);
        _current.Value = _owner.Tighten(limits);
    }

    /// <summary>Applies limits the owner changed.</summary>
    /// <param name="limits">The owner's limits.</param>
    internal void SetOwner(NodeLimits limits)
    {
        _owner = limits;
        _current.Value = limits.Tighten(_store.LoadMasterLimits() ?? limits);
    }
}
