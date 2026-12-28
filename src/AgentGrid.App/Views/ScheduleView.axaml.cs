// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Lists the scheduled tasks and lets the user write new ones.</summary>
internal sealed partial class ScheduleView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="ScheduleView"/> class.</summary>
    public ScheduleView() => InitializeComponent();

    /// <summary>Opens the service inbox for this Master.</summary>
    /// <param name="sender">The connectors button.</param>
    /// <param name="e">Click details.</param>
    internal async void OnChannels(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window { DataContext: MainViewModel main } owner)
        {
            await new ChannelWindow(main).ShowDialog(owner);
        }
    }

    /// <summary>Opens the bot editor on the selected computer.</summary>
    /// <param name="sender">The management button.</param>
    /// <param name="e">Click details.</param>
    internal async void OnBots(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window { DataContext: MainViewModel main } owner)
        {
            await new BotWindow(main).ShowDialog(owner);
        }
    }
}
