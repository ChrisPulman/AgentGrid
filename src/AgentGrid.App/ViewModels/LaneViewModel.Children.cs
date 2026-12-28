// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Groups provider-native children under their owning lane.</summary>
internal sealed partial class LaneViewModel
{
    /// <summary>Gets the provider's own children.</summary>
    public ObservableCollection<NativeChildViewModel> NativeChildren { get; } = [];

    /// <summary>Gets or sets the inspected child.</summary>
    public NativeChildViewModel? SelectedChild { get; set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether child details are available.</summary>
    public bool HasNativeChildren => NativeChildren.Count > 0;

    /// <summary>Gets or sets the authenticated command sender.</summary>
    internal Func<Guid, NativeChildEvent, bool, string, Task<string>>? ControlChild { get; set; }

    /// <summary>Finds a provider child without consulting other grid runs.</summary>
    /// <param name="id">Local identifier.</param>
    /// <returns>The matching child.</returns>
    internal NativeChildViewModel? FindChild(string id)
    {
        foreach (var child in NativeChildren)
        {
            if (child.Id == id)
            {
                return child;
            }
        }

        return null;
    }

    /// <summary>Applies a child event without updating task totals.</summary>
    /// <param name="update">Child activity.</param>
    private void ShowChild(NativeChildEvent update)
    {
        var child = FindChild(update.Id);
        if (child is null)
        {
            child = new(this, update.Id, NativeChildren.Count + 1);
            NativeChildren.Add(child);
            SelectedChild ??= child;
            Raise(nameof(HasNativeChildren));
        }

        child.Apply(update);
        if (update.Name.Length > 0)
        {
            foreach (var other in NativeChildren)
            {
                other.RefreshParent();
            }
        }
    }

    /// <summary>Checks whether the process still accepts commands.</summary>
    private void CheckChildren()
    {
        if (Phase.IsFinished || Phase is RunPhase.Paused or RunPhase.Pausing)
        {
            EndChildren();
        }
    }

    /// <summary>Retires routes when the owning attempt ends.</summary>
    private void EndChildren()
    {
        foreach (var child in NativeChildren)
        {
            child.End();
        }
    }
}
