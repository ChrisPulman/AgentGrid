// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace AgentGrid.App.Views;

/// <summary>Shows a Markdown text with lists, quotations, tables and links.</summary>
internal sealed class MarkdownView : StackPanel
{
    /// <summary>The text.</summary>
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<MarkdownView, string?>(nameof(Text));

    /// <summary>Whether Markdown formatting is enabled.</summary>
    public static readonly StyledProperty<bool> IsFormattedProperty = AvaloniaProperty.Register<MarkdownView, bool>(nameof(IsFormatted), true);

    /// <summary>How far each level of a list is moved to the right.</summary>
    private const double LevelWidth = 20;

    /// <summary>The space between two parts.</summary>
    private const double Gap = 6;

    /// <summary>The widest cell of a table.</summary>
    private const double MaxCell = 360;

    /// <summary>What is shown now.</summary>
    private List<MarkdownBlock> _blocks = [];

    /// <summary>Gets or sets the text.</summary>
    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether the text has marks.</summary>
    public bool IsFormatted
    {
        get => GetValue(IsFormattedProperty);
        set => SetValue(IsFormattedProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether transcript mathematics is rendered.</summary>
    internal bool MathEnabled
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            _blocks = [];
            Children.Clear();
            Show();
        }
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsFormattedProperty)
        {
            _blocks = [];
            Children.Clear();
            Show();
        }
        else if (change.Property == TextProperty)
        {
            Show();
        }
    }

    /// <summary>Creates a line across the page.</summary>
    /// <returns>What is shown.</returns>
    private static Border CreateRule()
    {
        var rule = new Border();
        rule.Classes.Add(nameof(rule));
        return rule;
    }

    /// <summary>Creates an entry of a list.</summary>
    /// <param name="block">The entry.</param>
    /// <returns>What is shown.</returns>
    private Grid CreateItem(in MarkdownBlock block)
    {
        var content = CreateText(block.Text, isFormatted: true);
        Grid.SetColumn(content, 1);
        return new()
        {
            ColumnDefinitions = new("Auto,*"),
            Margin = new(block.Level * LevelWidth, 0, 0, 0),
            Children = { new SelectableTextBlock { Text = block.Marker, MinWidth = LevelWidth, Margin = new(0, 0, Gap, 0) }, content },
        };
    }

    /// <summary>Creates a quotation.</summary>
    /// <param name="block">The quotation.</param>
    /// <returns>What is shown.</returns>
    private Border CreateQuote(in MarkdownBlock block)
    {
        var quote = new Border { Child = CreateText(block.Text, isFormatted: true) };
        quote.Classes.Add(nameof(quote));
        return quote;
    }

    /// <summary>Creates a heading.</summary>
    /// <param name="block">The heading.</param>
    /// <returns>What is shown.</returns>
    private Control CreateHeading(in MarkdownBlock block)
    {
        var heading = CreateText(block.Text, isFormatted: true);
        heading.Classes.Add(nameof(heading));
        return heading;
    }

    /// <summary>Creates a table. A wide one can be moved sideways.</summary>
    /// <param name="block">The table.</param>
    /// <returns>What is shown.</returns>
    private ScrollViewer CreateTable(in MarkdownBlock block)
    {
        var rows = block.Text.Split('\n');
        var sides = MarkdownReader.ReadCells(rows[1]);
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var unused in sides)
        {
            grid.ColumnDefinitions.Add(new(GridLength.Auto));
        }

        for (var index = 0; index < rows.Length; index++)
        {
            // The second line has only signs.
            if (index == 1)
            {
                continue;
            }

            var cells = MarkdownReader.ReadCells(rows[index]);
            for (var column = 0; column < sides.Count; column++)
            {
                var cell = CreateCell(column < cells.Count ? cells[column] : string.Empty, sides[column], isHead: index == 0);
                Grid.SetRow(cell, grid.RowDefinitions.Count);
                Grid.SetColumn(cell, column);
                grid.Children.Add(cell);
            }

            grid.RowDefinitions.Add(new(GridLength.Auto));
        }

        return new() { Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    /// <summary>Creates a cell of a table.</summary>
    /// <param name="text">Its text.</param>
    /// <param name="side">The signs that say which side the text is on.</param>
    /// <param name="isHead">Whether it names the column.</param>
    /// <returns>What is shown.</returns>
    private Border CreateCell(string text, string side, bool isHead)
    {
        var content = CreateText(text, isFormatted: true);
        content.MaxWidth = MaxCell;
        _ = content.SetValue(TextBlock.TextAlignmentProperty, (side.StartsWith(':'), side.EndsWith(':')) switch
        {
            (true, true) => TextAlignment.Center,
            (false, true) => TextAlignment.Right,
            _ => TextAlignment.Left,
        });
        var cell = new Border { Child = content };
        cell.Classes.Add(nameof(cell));
        cell.Classes.Set("head", isHead);
        return cell;
    }

    /// <summary>Creates one part of the text.</summary>
    /// <param name="block">The part.</param>
    /// <param name="isFormatted">Whether it has marks.</param>
    /// <returns>What is shown.</returns>
    private Control Create(in MarkdownBlock block, bool isFormatted) => block.Kind switch
    {
        MarkdownKind.Heading => CreateHeading(block),
        MarkdownKind.Item => CreateItem(block),
        MarkdownKind.Quote => CreateQuote(block),
        MarkdownKind.Rule => CreateRule(),
        MarkdownKind.Table => CreateTable(block),
        MarkdownKind.Code => new RichText(block.Text, false) { FontFamily = new("Cascadia Mono,Consolas,monospace") },
        _ => CreateText(block.Text, isFormatted),
    };

    /// <summary>Creates a paragraph with optional native mathematics.</summary>
    /// <param name="text">The paragraph source.</param>
    /// <param name="isFormatted">Whether formatting is enabled.</param>
    /// <returns>The paragraph content.</returns>
    private Control CreateText(string text, bool isFormatted) => MathEnabled && isFormatted && MathView.HasMath(text)
        ? new MathView(text)
        : new RichText(text, isFormatted);

    /// <summary>Counts the parts at the start that have not changed.</summary>
    /// <param name="blocks">The new parts.</param>
    /// <returns>Their number.</returns>
    private int CountSame(List<MarkdownBlock> blocks)
    {
        var limit = Math.Min(blocks.Count, _blocks.Count);
        var same = 0;
        while (same < limit && blocks[same] == _blocks[same])
        {
            same++;
        }

        return same;
    }

    /// <summary>Shows the text. While an agent writes, only the last part changes, so the others stay.</summary>
    private void Show()
    {
        var text = Text ?? string.Empty;
        var blocks = IsFormatted ? MarkdownReader.Read(text) : [new(MarkdownKind.Text, text)];
        var same = CountSame(blocks);
        Children.RemoveRange(same, Children.Count - same);
        for (var index = same; index < blocks.Count; index++)
        {
            var part = Create(blocks[index], IsFormatted);
            var isList = index > 0 && blocks[index].Kind == MarkdownKind.Item && blocks[index - 1].Kind == MarkdownKind.Item;
            part.Margin = new(part.Margin.Left, index == 0 || isList ? 0 : Gap, 0, 0);
            Children.Add(part);
        }

        _blocks = blocks;
    }
}
