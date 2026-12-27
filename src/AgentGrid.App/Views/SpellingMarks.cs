// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;

namespace AgentGrid.App.Views;

/// <summary>Draws a wavy line under words that are not spelled right.</summary>
/// <param name="presenter">Shows the text.</param>
internal sealed class SpellingMarks(TextPresenter presenter) : Control
{
    /// <summary>The width of half a wave.</summary>
    private const double Step = 2;

    /// <summary>The height of a wave.</summary>
    private const double WaveHeight = 2;

    /// <summary>The space between the line and the lower edge of the text.</summary>
    private const double Gap = 3;

    /// <summary>The thickness of the line.</summary>
    private const double Thickness = 1.2;

    /// <summary>Gets or sets the words.</summary>
    internal IReadOnlyList<WordRange> Words
    {
        get;
        set
        {
            field = value;
            InvalidateVisual();
        }
    } = [];

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        if (Words.Count == 0 || !this.TryFindResource("BadBrush", ActualThemeVariant, out var found) || found is not IBrush brush)
        {
            return;
        }

        var pen = new Pen(brush, Thickness);
        var length = presenter.Text?.Length ?? 0;
        foreach (var word in Words)
        {
            // The text can be shorter already than it was at the last check.
            if (word.End > length)
            {
                continue;
            }

            foreach (var place in presenter.TextLayout.HitTestTextRange(word.Start, word.Length))
            {
                context.DrawGeometry(null, pen, CreateWave(place));
            }
        }
    }

    /// <summary>Creates the line under a word.</summary>
    /// <param name="place">Where the word is.</param>
    /// <returns>The line.</returns>
    private static StreamGeometry CreateWave(in Rect place)
    {
        var wave = new StreamGeometry();
        using var line = wave.Open();
        var isUp = false;
        line.BeginFigure(new(place.Left, place.Bottom - Gap + WaveHeight), isFilled: false);
        for (var x = place.Left + Step; x <= place.Right; x += Step)
        {
            isUp = !isUp;
            line.LineTo(new(x, place.Bottom - Gap + (isUp ? 0 : WaveHeight)));
        }

        line.EndFigure(isClosed: false);
        return wave;
    }
}
