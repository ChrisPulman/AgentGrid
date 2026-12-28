// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Settings;
using ReactiveUI.Primitives.Signals;

namespace AgentGrid.Engine.Hosting;

/// <summary>Combines the owner's limits with those a master chose. The stricter value always wins, except that the owner can always choose again.</summary>
internal sealed class NodeLimitsPolicy : IDisposable
{
    /// <summary>Lets one change happen at a time. Masters and the owner make them on different threads.</summary>
    private readonly Lock _gate = new();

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

    /// <summary>Applies a master's choice. Only the owner's own master changes the owner's settings too.</summary>
    /// <param name="limits">The limits.</param>
    /// <param name="isOwner">Whether the owner of this host has chosen them.</param>
    internal void Apply(NodeLimits limits, bool isOwner)
    {
        lock (_gate)
        {
            if (isOwner)
            {
                _owner = limits;
                _store.SaveSettings(_store.LoadSettings() with { Limits = limits });
            }

            _store.SaveMasterLimits(limits);
            _current.Value = _owner.Tighten(limits);
        }
    }

    /// <summary>Reads and applies owner changes under the same gate as local and paired writes.</summary>
    /// <param name="settings">The live settings of this node.</param>
    /// <returns>Whether the node should refresh its other settings.</returns>
    internal bool ReloadOwner(OwnerSettings settings)
    {
        lock (_gate)
        {
            if (!settings.Reload())
            {
                return false;
            }

            var limits = settings.Current.Limits;
            if (limits != _owner)
            {
                _owner = limits;
                _store.SaveMasterLimits(limits);
            }

            _current.Value = limits.Tighten(_store.LoadMasterLimits() ?? limits);
            return true;
        }
    }
}
