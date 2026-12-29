// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Repositories;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Opens remote change review on the active project node.</summary>
internal sealed partial class ProjectView
{
    /// <summary>Issues a command only on the original project and node.</summary>
    /// <param name="main">Master.</param>
    /// <param name="project">Selected project.</param>
    /// <param name="place">Pinned location.</param>
    /// <param name="command">Reviewed operation.</param>
    /// <returns>The node response.</returns>
    /// <exception cref="IOException">Project changed.</exception>
    internal static Task<ProjectAnswer> ExecuteAsync(MainViewModel main, ProjectViewModel project, PlaceViewModel place, ProjectCommand command)
    {
        if (main.Projects.Selected != project || project.Place != place)
        {
            throw new IOException("Reopen change requests for the current project.");
        }

        if (command.Action is ProjectAction.ForgePublish or ProjectAction.ForgeCheckout or ProjectAction.ForgeMerge)
        {
            main.RequireIdleRoot(project.Info.Id, place.Path, place.HostId);
        }

        return project.ForgeAsync(place, command);
    }

    /// <summary>Leaves a scoped fix in an empty composer for the user to review.</summary>
    /// <param name="main">Master.</param>
    /// <param name="project">Selected project.</param>
    /// <param name="place">Pinned checkout.</param>
    /// <param name="prompt">Quoted review evidence.</param>
    /// <exception cref="IOException">A different task is being prepared.</exception>
    internal static void Prepare(MainViewModel main, ProjectViewModel project, PlaceViewModel place, string prompt)
    {
        if (main.Composer.HasDraft || main.IsSending || main.Projects.Selected != project || project.Place != place)
        {
            throw new IOException("Keep the same checkout and save the current draft before preparing a fix.");
        }

        main.StartNew();
        main.Composer.Prompt = prompt;
    }

    /// <summary>Opens the provider workspace using the current origin without any embedded credentials.</summary>
    /// <param name="sender">Source button.</param>
    /// <param name="args">Click event.</param>
    internal void OnRepository(object? sender, RoutedEventArgs args)
    {
        if (DataContext is ProjectViewModel project && TopLevel.GetTopLevel(this) is Window { DataContext: MainViewModel main } owner)
        {
            new RepositoryHubWindow(main.Projects.Finder, RepositoryPages.FromRemote(project.Info.Remote)).Show(owner);
        }
    }

    /// <summary>Routes the inspected repository to the selected host.</summary>
    /// <param name="sender">Button.</param>
    /// <param name="args">Click.</param>
    internal async void OnForge(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not ProjectViewModel { Place: { } place } project || TopLevel.GetTopLevel(this) is not Window { DataContext: MainViewModel main } owner)
        {
            return;
        }

        try
        {
            var model = new ForgeManager(
                command => ExecuteAsync(main, project, place, command),
                prompt => Prepare(main, project, place, prompt));
            await new ForgeWindow(model, place.Text).ShowDialog(owner);
            await project.RefreshAsync();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            main.Confirm.Tell("Change requests unavailable", error.Message);
        }
    }
}
