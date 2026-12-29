// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;

namespace AgentGrid.App.Views;

/// <summary>Formats Markdown in the native draft editor while retaining every source offset.</summary>
internal sealed class PromptPresenter : TextPresenter
{
    /// <summary>The heading size relative to editable body text.</summary>
    private const double HeadingScale = 1.2;

    /// <summary>The subpixel tolerance before rebuilding wrapped layout.</summary>
    private const double WidthTolerance = 0.01;

    /// <summary>The font used for literal code.</summary>
    private static readonly FontFamily _codeFont = new("Cascadia Mono,Consolas,Menlo,DejaVu Sans Mono,monospace");

    /// <summary>The source most recently parsed for formatting.</summary>
    private string? _formattedText;

    /// <summary>The reusable source style map.</summary>
    private PromptFormat[] _formats = [];

    /// <summary>The wrapping width supplied by the native editor's measure pass.</summary>
    private double _layoutWidth = double.PositiveInfinity;

    /// <summary>Initializes a new instance of the <see cref="PromptPresenter"/> class.</summary>
    public PromptPresenter() => ActualThemeVariantChanged += OnThemeChanged;

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Math.Abs(_layoutWidth - availableSize.Width) > WidthTolerance)
        {
            _layoutWidth = availableSize.Width;
            InvalidateTextLayout();
        }

        return base.MeasureOverride(availableSize);
    }

    /// <inheritdoc/>
    protected override TextLayout CreateTextLayout()
    {
        // The native presenter owns IME composition, including its temporary source offsets.
        if (!string.IsNullOrEmpty(PreeditText) || string.IsNullOrEmpty(Text))
        {
            return base.CreateTextLayout();
        }

        if (_formattedText != Text)
        {
            _formattedText = Text;
            _formats = PromptMarkdown.Read(Text);
        }

        if (_formats.Length == 0)
        {
            return base.CreateTextLayout();
        }

        var typeface = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
        return new(
            Text,
            typeface,
            FontSize,
            Foreground,
            textAlignment: TextAlignment,
            textWrapping: TextWrapping,
            flowDirection: FlowDirection,
            maxWidth: _layoutWidth,
            lineHeight: LineHeight,
            letterSpacing: LetterSpacing,
            fontFeatures: FontFeatures,
            textStyleOverrides: CreateStyleSpans());
    }

    /// <summary>Selects the emphasis decoration for a source role.</summary>
    /// <param name="format">The source roles.</param>
    /// <returns>The decoration collection.</returns>
    private static TextDecorationCollection? Decorations(PromptFormat format)
    {
        if ((format & PromptFormat.Strike) != 0)
        {
            return TextDecorations.Strikethrough;
        }

        return (format & PromptFormat.Link) != 0 ? TextDecorations.Underline : null;
    }

    /// <summary>Splits the cached styles at native selection boundaries.</summary>
    /// <returns>Source ranges with selection-aware foreground colors.</returns>
    private List<ValueSpan<TextRunProperties>> CreateStyleSpans()
    {
        var spans = new List<ValueSpan<TextRunProperties>>();
        var selectionStart = Math.Min(SelectionStart, SelectionEnd);
        var selectionEnd = Math.Max(SelectionStart, SelectionEnd);
        for (var start = 0; start < _formats.Length;)
        {
            var format = _formats[start];
            var selected = start >= selectionStart && start < selectionEnd;
            var end = start + 1;
            while (end < _formats.Length && _formats[end] == format && (end >= selectionStart && end < selectionEnd) == selected)
            {
                end++;
            }

            spans.Add(new(start, end - start, Properties(format, selected)));
            start = end;
        }

        return spans;
    }

    /// <summary>Builds source styling while preserving the native selected-text foreground.</summary>
    /// <param name="format">The source's Markdown roles.</param>
    /// <param name="selected">Whether the range belongs to the native selection.</param>
    /// <returns>The visual text properties.</returns>
    private GenericTextRunProperties Properties(PromptFormat format, bool selected)
    {
        var typeface = new Typeface(
            (format & PromptFormat.Code) != 0 ? _codeFont : FontFamily,
            (format & PromptFormat.Italic) != 0 ? FontStyle.Italic : FontStyle,
            (format & PromptFormat.Bold) != 0 ? FontWeight.Bold : FontWeight,
            FontStretch);
        return new(
            typeface,
            (format & PromptFormat.Heading) != 0 ? FontSize * HeadingScale : FontSize,
            textDecorations: Decorations(format),
            foregroundBrush: selected ? SelectionForegroundBrush ?? Foreground : ForegroundFor(format),
            fontFeatures: FontFeatures);
    }

    /// <summary>Selects a source role's foreground from the current theme.</summary>
    /// <param name="format">The source roles.</param>
    /// <returns>The inherited or themed foreground.</returns>
    private IBrush? ForegroundFor(PromptFormat format)
    {
        if ((format & PromptFormat.Muted) != 0)
        {
            return Brush("QuietBrush");
        }

        return (format & PromptFormat.Link) != 0 ? Brush("AccentBrush") : Foreground;
    }

    /// <summary>Resolves a theme palette brush without replacing inherited editor colors.</summary>
    /// <param name="key">The palette resource.</param>
    /// <returns>The themed brush or normal editor foreground.</returns>
    private IBrush? Brush(string key) => this.TryFindResource(key, ActualThemeVariant, out var resource) && resource is IBrush brush ? brush : Foreground;

    /// <summary>Refreshes source delimiter and link colors when switching themes.</summary>
    /// <param name="sender">The presenter.</param>
    /// <param name="args">The theme notification.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnThemeChanged(object? sender, EventArgs args) => InvalidateTextLayout();
}
