// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Connectors;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Reviews messages and replies in six independent sessions.</summary>
internal sealed partial class ChannelWindow : Window
{
    /// <summary>Shared stateless transport that never forwards credentials on redirect.</summary>
    private static readonly HttpClient _client = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>The Master owning this window.</summary>
    private readonly MainViewModel _main;

    /// <summary>Account state, cleared on close.</summary>
    private readonly ChannelConnection[] _accounts;

    /// <summary>Initializes a new instance of the <see cref="ChannelWindow"/> class.</summary>
    /// <param name="main">Connected Master.</param>
    /// <param name="client">Optional isolated transport for previews.</param>
    internal ChannelWindow(MainViewModel main, HttpClient? client = null)
    {
        _main = main;
        var http = new ChannelHttp(client ?? _client);
        _accounts =
        [
            new(main, ChannelKind.Slack, new SlackChannel(http)),
            new(main, ChannelKind.Discord, new DiscordChannel(http)),
            new(main, ChannelKind.Telegram, new TelegramChannel(http)),
            new(main, ChannelKind.GitHub, new GitHubChannel(http)),
            new(main, ChannelKind.Linear, new LinearChannel(http)),
            new(main, ChannelKind.Google, new GoogleChannel(http)),
        ];
        InitializeComponent();
        Services.ItemsSource = _accounts;
        Services.SelectedIndex = 0;
    }

/// <summary>Displays the selected connection without copying its draft or credentials.</summary>
    /// <param name="sender">Service list.</param>
    /// <param name="e">Selection details.</param>
    internal void OnService(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: ChannelConnection account })
        {
            DataContext = account;
        }
    }

    /// <summary>Invokes only user-selected actions.</summary>
    /// <param name="sender">Action button.</param>
    /// <param name="e">Click details.</param>
    internal async void OnAction(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ChannelConnection account || sender is not Button button)
        {
            return;
        }

        switch (button.Tag)
        {
            case "Read":
                {
                    await account.RefreshAsync();
                    break;
                }

            case "Disconnect":
                {
                    account.Disconnect();
                    break;
                }

            case "Start":
                {
                    account.ReviewTask();
                    break;
                }

            case "Progress":
                {
                    account.DraftProgress();
                    break;
                }

            case "Send":
                {
                    account.ReviewReply();
                    break;
                }

            case "Open":
                {
                    if (account.Linked is { } thread)
                    {
                        _main.Settings.Close();
                        _main.Selected = thread;
                        Close();
                    }

                    break;
                }
        }
    }

    /// <inheritdoc/>
    protected override void OnClosed(EventArgs e)
    {
        foreach (var account in _accounts)
        {
            account.Dispose();
        }

        base.OnClosed(e);
    }
}
