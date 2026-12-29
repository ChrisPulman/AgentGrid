// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace AgentGrid.App.Views;

/// <summary>Shows the settings that only the owner of this computer can change.</summary>
internal sealed partial class LocalNodeView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="LocalNodeView"/> class.</summary>
    public LocalNodeView()
    {
        InitializeComponent();
        ProfileNotice.SizeChanged += OnProfileSized;
    }

    /// <summary>Shows the login command after the new account changes the height of the list.</summary>
    /// <param name="sender">The sign-in notice.</param>
    /// <param name="args">The previous and current sizes.</param>
    private void OnProfileSized(object? sender, SizeChangedEventArgs args)
    {
        if (args.PreviousSize.Height == 0 && args.NewSize.Height > 0)
        {
            Dispatcher.UIThread.Post(ProfileNotice.BringIntoView, DispatcherPriority.Loaded);
        }
    }

    /// <summary>Lets the user choose a folder of this computer.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The click.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnChooseFolder(object? sender, RoutedEventArgs e) => _ = ChooseFolderAsync(sender == ProfileBrowse);

    /// <summary>Shows the folder dialog of the operating system.</summary>
    /// <param name="profile">Whether this is the agent settings folder.</param>
    /// <returns>A task that ends when the user has chosen.</returns>
    private async Task ChooseFolderAsync(bool profile)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanPickFolder: true } storage || DataContext is not SettingsViewModel { Local: { } local, Agents: { } agents })
        {
            return;
        }

        var current = profile ? agents.Home : local.Folder;
        var start = Directory.Exists(current) ? await storage.TryGetFolderFromPathAsync(current) : null;
        var title = profile ? "Agent settings folder" : "Folder without a project";
        var folders = await storage.OpenFolderPickerAsync(new() { Title = title, SuggestedStartLocation = start });
        if (folders is not [var folder] || folder.TryGetLocalPath() is not { } path)
        {
            return;
        }

        if (profile)
        {
            agents.Home = path;
        }
        else
        {
            local.Folder = path;
        }
    }
}
