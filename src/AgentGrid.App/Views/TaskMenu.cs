// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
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
