// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Shows what can be done with a task or a project of the list.</summary>
internal static class TaskMenu
{
    /// <summary>Shows the menu.</summary>
    /// <param name="target">What the user has clicked on.</param>
    /// <param name="tasks">The list.</param>
    /// <param name="rename">Lets the user write another name for a task.</param>
    /// <returns>Whether there is something to do with it.</returns>
    internal static bool Show(Control target, TaskListViewModel tasks, Action<ThreadViewModel> rename)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.Pointer };
        switch (target.DataContext)
        {
            case ThreadViewModel thread:
                {
                    var reason = tasks.Owner.DescribeDuty(thread);
                    if (tasks.Owner is TaskKeeper keeper && thread.Project is not null)
                    {
                        _ = menu.Items.Add(CreateCheckpointMenu(keeper.Checkpoints, thread));
                    }

                    Add(menu, "Rename", "F2", () => rename(thread));
                    Add(menu, "Delete…", "Delete", () => tasks.Owner.Delete(thread));
                    if (reason.Length > 0)
                    {
                        var entry = (MenuItem)menu.Items[^1]!;
                        entry.IsEnabled = false;
                        ToolTip.SetTip(entry, reason);
                        ToolTip.SetShowOnDisabled(entry, value: true);
                    }

                    break;
                }

            case TaskGroupViewModel { Project: { } project }:
                {
                    Add(menu, "Remove project…", null, () => tasks.Owner.Remove(project));
                    break;
                }

            default:
                return false;
        }

        menu.ShowAt(target, showAtPointer: true);
        return true;
    }

    /// <summary>Loads checkpoint choices only when the user opens their submenu.</summary>
    /// <param name="review">The workflow.</param>
    /// <param name="thread">The task.</param>
    /// <returns>The submenu.</returns>
    private static MenuItem CreateCheckpointMenu(CheckpointReview review, ThreadViewModel thread)
    {
        var menu = new MenuItem { Header = "Restore a turn…", IsEnabled = !thread.IsActive };
        _ = menu.Items.Add(new MenuItem { Header = "Loading retained turns…", IsEnabled = false });
        var requested = false;
        menu.PropertyChanged += (_, change) =>
        {
            if (change.Property == MenuItem.IsSubMenuOpenProperty && menu.IsSubMenuOpen && !requested)
            {
                requested = true;
                _ = FillCheckpointsAsync(menu, review, thread);
            }
        };
        return menu;
    }

    /// <summary>Offers separate file and conversation recovery choices for retained turns.</summary>
    /// <param name="menu">The submenu.</param>
    /// <param name="review">The workflow.</param>
    /// <param name="thread">The task.</param>
    /// <returns>The operation.</returns>
    private static async Task FillCheckpointsAsync(MenuItem menu, CheckpointReview review, ThreadViewModel thread)
    {
        var turns = await review.ListAsync(thread);
        menu.Items.Clear();
        foreach (var turn in turns)
        {
            if (!turn.IsComplete)
            {
                continue;
            }

            var item = new MenuItem { Header = turn.Created.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture) };
            var files = new MenuItem { Header = $"Review file restore ({turn.Paths.Length})", IsEnabled = turn.Paths.Length > 0 };
            var conversation = new MenuItem { Header = "Review conversation draft" };
            files.Click += (_, _) => _ = review.ReviewAsync(thread, turn, files: true);
            conversation.Click += (_, _) => _ = review.ReviewAsync(thread, turn, files: false);
            _ = item.Items.Add(files);
            _ = item.Items.Add(CreateFileMenu(review, thread, turn));
            _ = item.Items.Add(conversation);
            _ = menu.Items.Add(item);
        }

        if (menu.Items.Count == 0)
        {
            _ = menu.Items.Add(new MenuItem { Header = "No completed turns retained", IsEnabled = false });
        }
    }

    /// <summary>Lets the user exclude unrelated changes by restoring one explicit file.</summary>
    /// <param name="review">The workflow.</param>
    /// <param name="thread">The task.</param>
    /// <param name="turn">The turn.</param>
    /// <returns>The file selection menu.</returns>
    private static MenuItem CreateFileMenu(CheckpointReview review, ThreadViewModel thread, TurnCheckpoint turn)
    {
        var menu = new MenuItem { Header = "Review one file…", IsEnabled = turn.Paths.Length > 0 };
        foreach (var path in turn.Paths)
        {
            var item = new MenuItem { Header = path };
            item.Click += (_, _) => _ = review.ReviewAsync(thread, turn, files: true, paths: [path]);
            _ = menu.Items.Add(item);
        }

        return menu;
    }

    /// <summary>Adds an entry.</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="title">Its name.</param>
    /// <param name="key">The key that does the same, or <see langword="null"/>.</param>
    /// <param name="act">What it does.</param>
    private static void Add(MenuFlyout menu, string title, string? key, Action act)
    {
        var item = new MenuItem { Header = title, InputGesture = key is null ? null : Avalonia.Input.KeyGesture.Parse(key) };
        item.Click += (_, _) => act();
        _ = menu.Items.Add(item);
    }
}
