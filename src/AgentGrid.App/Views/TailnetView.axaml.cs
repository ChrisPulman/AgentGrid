// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Shows how far Tailscale on a computer is, and sets it up. The sign-in page opens by itself.</summary>
internal sealed partial class TailnetView : UserControl
{
    /// <summary>Where Tailscale lets its users sign in. Another computer names the page, so no other site opens without a click.</summary>
    private const string SignInHost = "login.tailscale.com";

    /// <summary>What is shown.</summary>
    private TailnetViewModel? _model;

    /// <summary>Initializes a new instance of the <see cref="TailnetView"/> class.</summary>
    public TailnetView() => InitializeComponent();

    /// <inheritdoc/>
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null)
        {
            _model.PropertyChanged -= OnChanged;
        }

        _model = DataContext as TailnetViewModel;
        if (_model is not null)
        {
            _model.PropertyChanged += OnChanged;
        }
    }

    /// <summary>Opens the sign-in page when it is known.</summary>
    /// <param name="sender">What is shown.</param>
    /// <param name="e">What has changed.</param>
    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TailnetViewModel.Link) && IsEffectivelyVisible && _model?.Link is { Host: SignInHost } page)
        {
            _ = TopLevel.GetTopLevel(this)?.Launcher.LaunchUriAsync(page);
        }
    }
}
