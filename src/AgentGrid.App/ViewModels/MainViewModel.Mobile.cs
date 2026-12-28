// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Mobile;

namespace AgentGrid.App.ViewModels;

/// <summary>Owns the optional mobile listener.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Listener for this profile.</summary>
    private MobileHost? _mobile;

    /// <summary>Gets the owner's mobile access controls.</summary>
    internal MobileHost Mobile => _mobile ??= new(_store.Folder, HandleMobileAsync, MobileTasks);

    /// <summary>Restores conversations before accepting mobile commands.</summary>
    private void RestoreDesktop()
    {
        RestoreWorkspace();
        if (File.Exists(Path.Combine(_store.Folder, "mobile", "access.json")))
        {
            _ = Mobile;
        }
    }
}
