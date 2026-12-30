// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Coordinates the local update badge and the release lifecycle.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Gets a value indicating whether the single update entry should be visible.</summary>
    public bool HasUpdate => OwnUpdate.IsShown || Release.IsShown || (Release.IsBusy && Release.IsNewer);

    /// <summary>Gets whether a new channel can be selected without obscuring an in-flight update.</summary>
    public bool CanChangeReleaseChannel => !Release.IsBusy && !OwnUpdate.IsShown;

    /// <summary>Gets the next step of the update in the sidebar.</summary>
    public string UpdateLabel => (OwnUpdate.IsShown, Release.IsBusy) switch
    {
        (true, _) => OwnUpdate.Heading,
        (_, true) => "Updating AgentGrid…",
        _ => "Update available",
    };

    /// <summary>Tracks the release offer and local installation as one update.</summary>
    /// <param name="update">Local node update state.</param>
    private void FollowUpdates(HostUpdateViewModel? update)
    {
        Release.PropertyChanged += (_, _) => RefreshUpdateBadge();
        OwnUpdate.PropertyChanged += (_, _) => RefreshUpdateBadge();
        if (update is not null)
        {
            update.PropertyChanged += (_, args) => RefreshOwnUpdate(args.PropertyName);
        }
    }

    /// <summary>Refreshes the single update entry as an offer becomes an installation or restart.</summary>
    private void RefreshUpdateBadge()
    {
        Raise(nameof(HasUpdate));
        Raise(nameof(UpdateLabel));
        Raise(nameof(CanChangeReleaseChannel));
    }
}
