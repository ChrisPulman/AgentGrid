// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Engine.Browser;
using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Opens provider pages in an application-owned browser reserved for the user.</summary>
internal static class RepositoryBrowser
{
    /// <summary>The single app-wide window keeps the persistent profile exclusive.</summary>
    private static WorkspaceBrowserWindow? _window;

    /// <summary>Opens a deliberate user destination without importing command-line credentials.</summary>
    /// <param name="owner">Desktop window that owns the browsing surface.</param>
    /// <param name="url">Repository or review destination.</param>
    /// <exception cref="ArgumentException">The destination is not a supported provider.</exception>
    internal static void Open(Window owner, Uri url)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(url);
        if (!RepositoryBrowserAddress.Permitted(url))
        {
            throw new ArgumentException("Choose an HTTPS GitHub or Azure DevOps repository address.", nameof(url));
        }

        if (_window is null)
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AgentGrid", "repository-browser");
            var model = new WorkspaceBrowserViewModel(folder, userOnly: true);
            var window = new WorkspaceBrowserWindow(model) { Title = "Repository browser · User only" };
            _window = window;
            window.Closed += static (_, _) => _window = null;
            window.Show(owner);
        }

        _window.Activate();
        if (_window.DataContext is not WorkspaceBrowserViewModel browser)
        {
            return;
        }

        browser.Address = url.AbsoluteUri;
        _ = browser.NewTabAsync();
    }
}
