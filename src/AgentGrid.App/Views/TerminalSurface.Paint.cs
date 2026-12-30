// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using XTerm.Buffer;
using XTerm.Common;

namespace AgentGrid.App.Views;

/// <summary>Draws the terminal's styled cells directly into the native scene.</summary>
internal sealed partial class TerminalSurface : Control
{
    /// <summary>The font size within the fixed terminal grid.</summary>
    private const double TerminalFontSize = 14;

    /// <summary>The maximum retained text runs and shaped clusters.</summary>
    private const int MaximumCachedRuns = 512;

    /// <summary>The maximum retained color brushes.</summary>
    private const int MaximumCachedBrushes = 1024;

    /// <summary>The number of normal ANSI colors.</summary>
    private const int NormalAnsiColors = 8;

    /// <summary>The opacity used by faint text.</summary>
    private const byte DimAlpha = 140;

    /// <summary>The position of the red channel in a packed RGB value.</summary>
    private const int RedChannelShift = 16;

    /// <summary>The position of the green channel in a packed RGB value.</summary>
    private const int GreenChannelShift = 8;

    /// <summary>The neutral background before a terminal is attached.</summary>
    private const int EmptyBackground = 0x0D1117;

    /// <summary>The fraction representing half a cell.</summary>
    private const double HalfCell = 0.5;

    /// <summary>The subdivision used by fractional block characters.</summary>
    private const int BlockDivisions = 8;

    /// <summary>The opacity increment used by shaded blocks.</summary>
    private const double ShadeStep = 0.25;

    /// <summary>The width or height of the narrow cursor styles.</summary>
    private const double CursorThickness = 2;

    /// <summary>The thickness of text decorations and cursor outlines.</summary>
    private const double DecorationThickness = 1;

    /// <summary>The top-left quadrant bit.</summary>
    private const int TopLeftQuadrant = 1;

    /// <summary>The top-right quadrant bit.</summary>
    private const int TopRightQuadrant = 2;

    /// <summary>The bottom-left quadrant bit.</summary>
    private const int BottomLeftQuadrant = 4;

    /// <summary>The bottom-right quadrant bit.</summary>
    private const int BottomRightQuadrant = 8;

    /// <summary>The platform font fallbacks used for terminal text.</summary>
    private static readonly FontFamily TerminalFont = new("Cascadia Mono,Consolas,Menlo,DejaVu Sans Mono,monospace");

    /// <summary>The native fixed-advance runs shared by repeated rows.</summary>
    private readonly Dictionary<(string Text, bool Bold, bool Italic), GlyphRun> _glyphRuns = [];

    /// <summary>The shaped Unicode clusters shared by repeated cells.</summary>
    private readonly Dictionary<(string Text, bool Bold, bool Italic, int Color, bool Dim), FormattedText> _clusters = [];

    /// <summary>The bounded set of immutable brushes used by the current display.</summary>
    private readonly Dictionary<uint, ImmutableSolidColorBrush> _terminalBrushes = [];

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(Bounds.Size);
        var terminal = Screen;
        if (terminal is null)
        {
            context.FillRectangle(TerminalBrush(EmptyBackground), bounds);
            return;
        }

        var palette = terminal.Colors.Take();
        context.FillRectangle(TerminalBrush(terminal.ReverseVideo ? palette.Foreground : palette.Background), bounds);
        using var clip = context.PushClip(bounds);
        var rows = Math.Min(terminal.Rows, (int)Math.Ceiling(bounds.Height / CellHeight));
        var columns = Math.Min(terminal.Cols, (int)Math.Ceiling(bounds.Width / CellWidth));
        var firstRow = Math.Max(0, terminal.Buffer.YBase - ScrollRows);
        for (var row = 0; row < rows && firstRow + row < terminal.Buffer.Length; row++)
        {
            var line = terminal.Buffer.GetLine(firstRow + row);
            if (line is null)
            {
                continue;
            }

            var count = Math.Min(columns, line.Length);
            DrawBackgrounds(context, line, row, count, palette, terminal);
            DrawCharacters(context, line, row, count, palette, terminal);
        }

        DrawTerminalCursor(context, terminal, firstRow, rows, columns, palette);
    }

    /// <summary>Reads one ASCII run whose cells share all display attributes.</summary>
    /// <param name="line">The source line.</param>
    /// <param name="start">The initial column.</param>
    /// <param name="columns">The visible column count.</param>
    /// <param name="length">The number of cells read.</param>
    /// <returns>The text of the contiguous run.</returns>
    private static string ReadAsciiRun(BufferLine line, int start, int columns, out int length)
    {
        var attributes = line[start].Attributes;
        var end = start + 1;
        while (end < columns && IsAsciiCell(line[end]) && line[end].Attributes == attributes)
        {
            end++;
        }

        length = end - start;
        return string.Create(length, (Line: line, Start: start), static (characters, state) =>
        {
            for (var index = 0; index < characters.Length; index++)
            {
                characters[index] = state.Line[state.Start + index].Content[0];
            }
        });
    }

    /// <summary>Determines whether a cell can join an unshaped fixed-advance run.</summary>
    /// <param name="cell">The terminal cell.</param>
    /// <returns>Whether the cell contains one printable ASCII character.</returns>
    private static bool IsAsciiCell(BufferCell cell) => cell.Width == 1 && cell.Content is { Length: 1 } text && text[0] is >= ' ' and <= '~';

    /// <summary>Resolves the requested weight and slant in the terminal font family.</summary>
    /// <param name="attributes">The cell attributes.</param>
    /// <returns>The platform typeface for the cell.</returns>
    private static Typeface GetTerminalTypeface(AttributeData attributes) => new(
        TerminalFont,
        attributes.IsItalic() ? FontStyle.Italic : FontStyle.Normal,
        attributes.IsBold() ? FontWeight.Bold : FontWeight.Normal);

    /// <summary>Draws underline, strike-through, and overline in cell coordinates.</summary>
    /// <param name="context">The native drawing context.</param>
    /// <param name="attributes">The cell attributes.</param>
    /// <param name="brush">The resolved foreground brush.</param>
    /// <param name="place">The cell or run rectangle.</param>
    private static void DrawDecorations(DrawingContext context, AttributeData attributes, IBrush brush, in Rect place)
    {
        if (attributes.IsUnderline())
        {
            context.FillRectangle(brush, new(place.X, place.Bottom - CursorThickness, place.Width, DecorationThickness));
        }

        if (attributes.IsStrikethrough())
        {
            context.FillRectangle(brush, new(place.X, place.Y + (place.Height * HalfCell), place.Width, DecorationThickness));
        }

        if (attributes.IsOverline())
        {
            context.FillRectangle(brush, new(place.X, place.Y, place.Width, DecorationThickness));
        }
    }

    /// <summary>Resolves ANSI colors and inverse video against the live palette.</summary>
    /// <param name="palette">The current color palette.</param>
    /// <param name="attributes">The cell attributes.</param>
    /// <param name="brightBold">Whether bold uses bright ANSI colors.</param>
    /// <param name="reverseVideo">Whether the whole screen reverses colors.</param>
    /// <returns>The effective foreground and background RGB colors.</returns>
    private static (int Foreground, int Background) ResolveColors(ColorSnapshot palette, AttributeData attributes, bool brightBold, bool reverseVideo)
    {
        var mode = attributes.GetFgColorKind();
        var index = attributes.GetFgColor();
        if (brightBold && attributes.IsBold() && (mode is ColorMode.Palette16 or ColorMode.Palette256) && index < NormalAnsiColors)
        {
            index += NormalAnsiColors;
        }

        var foreground = ResolveColor(palette, mode, index, palette.Foreground);
        if (attributes.IsBold() && mode == ColorMode.Default && palette.Bold is { } bold)
        {
            foreground = bold;
        }

        var background = ResolveColor(palette, attributes.GetBgColorKind(), attributes.GetBgColor(), palette.Background);
        return attributes.IsInverse() != reverseVideo ? (background, foreground) : (foreground, background);
    }

    /// <summary>Resolves one default, palette, or true-color value.</summary>
    /// <param name="palette">The current color palette.</param>
    /// <param name="mode">The encoded color mode.</param>
    /// <param name="value">The palette index or RGB value.</param>
    /// <param name="fallback">The default RGB value.</param>
    /// <returns>The RGB color.</returns>
    private static int ResolveColor(ColorSnapshot palette, ColorMode mode, int value, int fallback) => mode switch
    {
        ColorMode.Palette16 or ColorMode.Palette256 => palette[Math.Clamp(value, 0, ColorPalette.Size - 1)],
        ColorMode.RGB => value,
        _ => fallback,
    };

    /// <summary>Paints Unicode blocks as exact rectangles, avoiding gaps in terminal logos.</summary>
    /// <param name="context">The native drawing context.</param>
    /// <param name="text">The cell text.</param>
    /// <param name="brush">The foreground brush.</param>
    /// <param name="place">The allocated cell rectangle.</param>
    /// <returns>Whether the cell was a supported block character.</returns>
    private static bool TryDrawBlock(DrawingContext context, string text, IBrush brush, in Rect place)
    {
        if (!IsBlock(text))
        {
            return false;
        }

        var code = text[0];
        if (code is >= '\u2581' and <= '\u2588')
        {
            var height = place.Height * (code - '\u2580') / BlockDivisions;
            context.FillRectangle(brush, new(place.X, place.Bottom - height, place.Width, height));
        }
        else if (code != '\u2580' && code <= '\u258F')
        {
            context.FillRectangle(brush, new(place.X, place.Y, place.Width * ('\u2590' - code) / BlockDivisions, place.Height));
        }
        else if (code is >= '\u2591' and <= '\u2593')
        {
            using var opacity = context.PushOpacity((code - '\u2590') * ShadeStep);
            context.FillRectangle(brush, place);
        }
        else if (code >= '\u2596')
        {
            DrawQuadrants(context, brush, place, QuadrantMask(code));
        }
        else
        {
            DrawEdgeBlock(context, code, brush, place);
        }

        return true;
    }

    /// <summary>Checks for a single Unicode block glyph.</summary>
    /// <param name="text">Current cell contents.</param>
    /// <returns>Whether this cell uses block geometry.</returns>
    private static bool IsBlock(string text) => text.Length == 1 && text[0] is >= '\u2580' and <= '\u259F';

    /// <summary>Paints the half and eighth blocks anchored to a cell edge.</summary>
    /// <param name="context">The native drawing context.</param>
    /// <param name="code">The Unicode block character.</param>
    /// <param name="brush">The foreground brush.</param>
    /// <param name="place">The allocated cell rectangle.</param>
    private static void DrawEdgeBlock(DrawingContext context, char code, IBrush brush, in Rect place)
    {
        var rectangle = code switch
        {
            '\u2580' => new Rect(place.X, place.Y, place.Width, place.Height * HalfCell),
            '\u2590' => new Rect(place.X + (place.Width * HalfCell), place.Y, place.Width * HalfCell, place.Height),
            '\u2594' => new Rect(place.X, place.Y, place.Width, place.Height / BlockDivisions),
            _ => new Rect(place.Right - (place.Width / BlockDivisions), place.Y, place.Width / BlockDivisions, place.Height),
        };
        context.FillRectangle(brush, rectangle);
    }

    /// <summary>Maps quadrant block characters to their occupied quadrants.</summary>
    /// <param name="code">The Unicode block character.</param>
    /// <returns>The occupied quadrant bits.</returns>
    private static int QuadrantMask(char code) => code switch
    {
        '\u2596' => BottomLeftQuadrant,
        '\u2597' => BottomRightQuadrant,
        '\u2598' => TopLeftQuadrant,
        '\u2599' => TopLeftQuadrant | BottomLeftQuadrant | BottomRightQuadrant,
        '\u259A' => TopLeftQuadrant | BottomRightQuadrant,
        '\u259B' => TopLeftQuadrant | TopRightQuadrant | BottomLeftQuadrant,
        '\u259C' => TopLeftQuadrant | TopRightQuadrant | BottomRightQuadrant,
        '\u259D' => TopRightQuadrant,
        '\u259E' => TopRightQuadrant | BottomLeftQuadrant,
        _ => TopRightQuadrant | BottomLeftQuadrant | BottomRightQuadrant,
    };

    /// <summary>Paints the filled quadrants of a block character.</summary>
    /// <param name="context">The native drawing context.</param>
    /// <param name="brush">The foreground brush.</param>
    /// <param name="place">The cell rectangle.</param>
    /// <param name="mask">The occupied quadrant bits.</param>
    private static void DrawQuadrants(DrawingContext context, IBrush brush, in Rect place, int mask)
    {
        var width = place.Width * HalfCell;
        var height = place.Height * HalfCell;
        if ((mask & TopLeftQuadrant) != 0)
        {
            context.FillRectangle(brush, new(place.X, place.Y, width, height));
        }

        if ((mask & TopRightQuadrant) != 0)
        {
            context.FillRectangle(brush, new(place.X + width, place.Y, width, height));
        }

        if ((mask & BottomLeftQuadrant) != 0)
        {
            context.FillRectangle(brush, new(place.X, place.Y + height, width, height));
        }

        if ((mask & BottomRightQuadrant) != 0)
        {
            context.FillRectangle(brush, new(place.X + width, place.Y + height, width, height));
        }
    }

    /// <summary>Releases native text resources when the terminal surface is detached.</summary>
    private void ClearRenderCache()
    {
        ClearGlyphRuns();
        _clusters.Clear();
        _terminalBrushes.Clear();
    }

    /// <summary>Releases the retained native glyph runs.</summary>
    private void ClearGlyphRuns()
    {
        foreach (var run in _glyphRuns.Values)
        {
            run.Dispose();
        }

        _glyphRuns.Clear();
    }

    /// <summary>Paints adjacent cells with the same background in one rectangle.</summary>
    /// <param name="context">The current native drawing context.</param>
    /// <param name="line">The terminal buffer line.</param>
    /// <param name="row">The visible grid row.</param>
    /// <param name="columns">The visible column count.</param>
    /// <param name="palette">The terminal's current color palette.</param>
    /// <param name="terminal">The attached terminal.</param>
    private void DrawBackgrounds(DrawingContext context, BufferLine line, int row, int columns, ColorSnapshot palette, XTerm.Terminal terminal)
    {
        var column = 0;
        while (column < columns)
        {
            var start = column;
            var background = ResolveColors(palette, line[column].Attributes, terminal.Options.DrawBoldTextInBrightColors, terminal.ReverseVideo).Background;
            column++;
            while (column < columns && ResolveColors(palette, line[column].Attributes, terminal.Options.DrawBoldTextInBrightColors, terminal.ReverseVideo).Background == background)
            {
                column++;
            }

            context.FillRectangle(TerminalBrush(background), new(start * CellWidth, row * CellHeight, (column - start) * CellWidth, CellHeight));
        }
    }

    /// <summary>Paints fixed-advance ASCII batches and separately shaped Unicode cells.</summary>
    /// <param name="context">The current native drawing context.</param>
    /// <param name="line">The terminal buffer line.</param>
    /// <param name="row">The visible grid row.</param>
    /// <param name="columns">The visible column count.</param>
    /// <param name="palette">The terminal's current color palette.</param>
    /// <param name="terminal">The attached terminal.</param>
    private void DrawCharacters(DrawingContext context, BufferLine line, int row, int columns, ColorSnapshot palette, XTerm.Terminal terminal)
    {
        var column = 0;
        while (column < columns)
        {
            var cell = line[column];
            if (cell.Width == 0 || cell.Attributes.IsInvisible())
            {
                column++;
                continue;
            }

            var start = column;
            var attributes = cell.Attributes;
            var colors = ResolveColors(palette, attributes, terminal.Options.DrawBoldTextInBrightColors, terminal.ReverseVideo);
            var color = colors.Foreground;
            var brush = TerminalBrush(color, attributes.IsDim());
            if (IsAsciiCell(cell))
            {
                var text = ReadAsciiRun(line, column, columns, out var length);
                var rectangle = new Rect(start * CellWidth, row * CellHeight, length * CellWidth, CellHeight);
                DrawAscii(context, text, attributes, brush, rectangle);
                DrawDecorations(context, attributes, brush, rectangle);
                column += length;
                continue;
            }

            var width = Math.Max(1, cell.Width);
            var place = new Rect(start * CellWidth, row * CellHeight, width * CellWidth, CellHeight);
            DrawCell(context, cell.Content, attributes, color, place);
            DrawDecorations(context, attributes, brush, place);
            column += width;
        }
    }

    /// <summary>Paints an ASCII run with an exact advance for each terminal column.</summary>
    /// <param name="context">The native drawing context.</param>
    /// <param name="text">The ASCII text.</param>
    /// <param name="attributes">The run attributes.</param>
    /// <param name="brush">The resolved foreground brush.</param>
    /// <param name="place">The grid rectangle allocated to the run.</param>
    private void DrawAscii(DrawingContext context, string text, AttributeData attributes, IBrush brush, in Rect place)
    {
        var run = GetGlyphRun(text, attributes);
        using var clip = context.PushClip(place);
        using var transform = context.PushTransform(Matrix.CreateTranslation(place.X, place.Y));
        context.DrawGlyphRun(brush, run);
    }

    /// <summary>Finds or creates a native run without invoking the text shaper.</summary>
    /// <param name="text">The ASCII text.</param>
    /// <param name="attributes">The run attributes.</param>
    /// <returns>The cached native glyph run.</returns>
    private GlyphRun GetGlyphRun(string text, AttributeData attributes)
    {
        var key = (text, attributes.IsBold(), attributes.IsItalic());
        if (_glyphRuns.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (_glyphRuns.Count >= MaximumCachedRuns)
        {
            ClearGlyphRuns();
        }

        var typeface = GetTerminalTypeface(attributes).GlyphTypeface;
        var glyphs = new GlyphInfo[text.Length];
        for (var index = 0; index < text.Length; index++)
        {
            glyphs[index] = new(typeface.CharacterToGlyphMap.GetGlyph(text[index]), index, CellWidth);
        }

        var metrics = typeface.Metrics;
        var scale = TerminalFontSize / metrics.DesignEmHeight;
        var ascent = Math.Abs(metrics.Ascent) * scale;
        var height = (Math.Abs(metrics.Ascent) + Math.Abs(metrics.Descent)) * scale;
        var baseline = ((CellHeight - height) * HalfCell) + ascent;
        var run = new GlyphRun(typeface, TerminalFontSize, text.AsMemory(), glyphs, new Point(0, baseline));
        _glyphRuns.Add(key, run);
        return run;
    }

    /// <summary>Paints one Unicode cluster, preserving its allocated terminal width.</summary>
    /// <param name="context">The native drawing context.</param>
    /// <param name="text">The complete cell cluster.</param>
    /// <param name="attributes">The cell attributes.</param>
    /// <param name="color">The resolved foreground RGB color.</param>
    /// <param name="place">The cell's grid rectangle.</param>
    private void DrawCell(DrawingContext context, string text, AttributeData attributes, int color, in Rect place)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var brush = TerminalBrush(color, attributes.IsDim());
        if (text is "─" or "━")
        {
            const int HeavyLine = 2;
            context.FillRectangle(brush, new(place.Left, place.Center.Y, place.Width, text == "─" ? 1 : HeavyLine));
            return;
        }

        if (TryDrawBlock(context, text, brush, place))
        {
            return;
        }

        var key = (text, attributes.IsBold(), attributes.IsItalic(), color, attributes.IsDim());
        if (_clusters.Count >= MaximumCachedRuns)
        {
            _clusters.Clear();
        }

        ref var formatted = ref CollectionsMarshal.GetValueRefOrAddDefault(_clusters, key, out _);
        formatted ??= new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, GetTerminalTypeface(attributes), TerminalFontSize, brush) { MaxLineCount = 1 };
        var scale = formatted.WidthIncludingTrailingWhitespace > place.Width ? place.Width / formatted.WidthIncludingTrailingWhitespace : 1;
        var left = place.X + ((place.Width - (formatted.WidthIncludingTrailingWhitespace * scale)) * HalfCell);
        var top = place.Y + ((place.Height - formatted.Height) * HalfCell);
        using var clip = context.PushClip(place);
        using var transform = context.PushTransform(new(scale, 0, 0, 1, left, top));
        context.DrawText(formatted, default);
    }

    /// <summary>Finds an immutable brush for an RGB color and optional faint text.</summary>
    /// <param name="rgb">The RGB color.</param>
    /// <param name="dim">Whether faint opacity applies.</param>
    /// <returns>The reusable native brush.</returns>
    private ImmutableSolidColorBrush TerminalBrush(int rgb, bool dim = false)
    {
        var color = Color.FromArgb(dim ? DimAlpha : byte.MaxValue, (byte)(rgb >> RedChannelShift), (byte)(rgb >> GreenChannelShift), (byte)rgb);
        var key = color.ToUInt32();
        if (_terminalBrushes.Count >= MaximumCachedBrushes)
        {
            _terminalBrushes.Clear();
        }

        ref var brush = ref CollectionsMarshal.GetValueRefOrAddDefault(_terminalBrushes, key, out _);
        brush ??= new(color);
        return brush;
    }

    /// <summary>Determines whether the cursor occupies the live visible viewport.</summary>
    /// <param name="terminal">The attached terminal.</param>
    /// <param name="row">The visible cursor row.</param>
    /// <param name="rows">The visible row count.</param>
    /// <param name="columns">The visible column count.</param>
    /// <returns>Whether the cursor can be drawn.</returns>
    private bool CursorWithinViewport(XTerm.Terminal terminal, int row, int rows, int columns) => terminal.CursorVisible && ScrollRows == 0 && row >= 0 && row < rows && columns > 0;

    /// <summary>Paints the terminal cursor only within the live viewport.</summary>
    /// <param name="context">The native drawing context.</param>
    /// <param name="terminal">The attached terminal.</param>
    /// <param name="firstRow">The absolute first visible row.</param>
    /// <param name="rows">The visible row count.</param>
    /// <param name="columns">The visible column count.</param>
    /// <param name="palette">The current terminal palette.</param>
    private void DrawTerminalCursor(DrawingContext context, XTerm.Terminal terminal, int firstRow, int rows, int columns, ColorSnapshot palette)
    {
        var row = terminal.Buffer.YBase + terminal.Buffer.Y - firstRow;
        if (!CursorWithinViewport(terminal, row, rows, columns))
        {
            return;
        }

        var column = Math.Clamp(terminal.Buffer.X, 0, columns - 1);
        var line = terminal.Buffer.GetLine(terminal.Buffer.YBase + terminal.Buffer.Y);
        var cell = line is not null && column < line.Length ? line[column] : BufferCell.Empty;
        var place = new Rect(column * CellWidth, row * CellHeight, Math.Max(1, cell.Width) * CellWidth, CellHeight);
        var brush = TerminalBrush(palette.Cursor);
        if (!IsFocused)
        {
            context.DrawRectangle(new Pen(brush), place.Deflate(HalfCell));
            return;
        }

        var cursor = terminal.Options.CursorStyle switch
        {
            CursorStyle.Bar => new Rect(place.X, place.Y, CursorThickness, place.Height),
            CursorStyle.Underline => new Rect(place.X, place.Bottom - CursorThickness, place.Width, CursorThickness),
            _ => place,
        };
        context.FillRectangle(brush, cursor);
        if (terminal.Options.CursorStyle != CursorStyle.Block || cell.Attributes.IsInvisible())
        {
            return;
        }

        var attributes = cell.Attributes;
        attributes.SetDim(false);
        if (IsAsciiCell(cell))
        {
            DrawAscii(context, cell.Content, attributes, TerminalBrush(palette.Background), place);
        }
        else
        {
            DrawCell(context, cell.Content, attributes, palette.Background, place);
        }
    }
}
