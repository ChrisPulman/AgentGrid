// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Shows a whole text that can be selected. The page and the command in it can be opened and copied.</summary>
internal sealed partial class AdviceView : UserControl
{
    /// <summary>The property behind <see cref="Text"/>.</summary>
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<AdviceView, string?>(nameof(Text));

    /// <summary>What the text asks for.</summary>
    private Advice _advice = new(null, string.Empty);

    /// <summary>Initializes a new instance of the <see cref="AdviceView"/> class.</summary>
    public AdviceView() => InitializeComponent();

    /// <summary>Gets or sets the text.</summary>
    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty)
        {
            Show(Text ?? string.Empty);
        }
    }

    /// <summary>Shows a text.</summary>
    /// <param name="text">The text.</param>
    private void Show(string text)
    {
        _advice = Advice.Read(text);
        Words.Text = text;
        PageLink.NavigateUri = _advice.Page;
        ToolTip.SetTip(PageLink, _advice.Page?.AbsoluteUri);
        PageLink.IsVisible = _advice.Page is not null;
        PageCopy.IsVisible = PageLink.IsVisible;
        CommandCopy.Content = new TextBlock { Text = $"Copy {_advice.Command}", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        CommandCopy.IsVisible = _advice.Command.Length > 0;
        Actions.IsVisible = PageLink.IsVisible || CommandCopy.IsVisible;
    }

    /// <summary>Copies the address of the page.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The click.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnCopyPage(object? sender, RoutedEventArgs e) => _ = CopyAsync(_advice.Page?.AbsoluteUri);

    /// <summary>Copies the command.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The click.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnCopyCommand(object? sender, RoutedEventArgs e) => _ = CopyAsync(_advice.Command);

    /// <summary>Puts a text on the clipboard.</summary>
    /// <param name="text">The text.</param>
    /// <returns>A task that ends when it can be pasted.</returns>
    private async Task CopyAsync(string? text)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }
}
