// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;

namespace AgentGrid.App.Views;

/// <summary>Routes deliberate desktop link clicks to an optional browser for this Master only.</summary>
internal sealed partial class MainWindow
{
    /// <summary>Only one browser window per Master.</summary>
    private WorkspaceBrowserWindow? _workspaceBrowser;

    /// <summary>Shows the profile manager and tab surface without launching Chromium.</summary>
    internal void ShowWorkspaceBrowser()
    {
        if (_workspaceBrowser is not null)
        {
            _workspaceBrowser.Activate();
            return;
        }

        if (DataContext is not MainViewModel model)
        {
            return;
        }

        var window = new WorkspaceBrowserWindow(model.CreateWorkspaceBrowser());
        _workspaceBrowser = window;
        window.Closed += (_, _) => _workspaceBrowser = null;
        window.Show(this);
    }

    /// <summary>Opens an explicitly clicked web link through the same origin review as the address bar.</summary>
    /// <param name="address">Destination from the rendered conversation.</param>
    /// <returns>Whether the window took ownership of this click.</returns>
    internal bool TryWorkspaceLink(Uri address)
    {
        if (_workspaceBrowser?.DataContext is not WorkspaceBrowserViewModel { HandleLinks: true } browser || address.Scheme is not ("http" or "https"))
        {
            return false;
        }

        _workspaceBrowser.Activate();
        browser.Address = address.AbsoluteUri;
        _ = browser.NewTabAsync();
        return true;
    }
}
