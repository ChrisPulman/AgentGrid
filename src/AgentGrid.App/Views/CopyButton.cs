// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;

namespace AgentGrid.App.Views;

/// <summary>Copies a text and says so.</summary>
internal sealed class CopyButton : Button
{
    /// <summary>The property behind <see cref="Text"/>.</summary>
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<CopyButton, string?>(nameof(Text));

    /// <summary>Gets or sets the text to copy.</summary>
    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <inheritdoc/>
    protected override Type StyleKeyOverride => typeof(Button);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected override void OnClick()
    {
        base.OnClick();
        _ = CopyAsync();
    }

    /// <summary>Puts the text on the clipboard.</summary>
    /// <returns>A task that ends when it can be pasted.</returns>
    private async Task CopyAsync()
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        await clipboard.SetTextAsync(Text);
        ButtonPresentation.Set(this, "Copied", "Caption-check");
    }
}
