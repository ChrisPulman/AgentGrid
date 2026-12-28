// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace AgentGrid.App.Views;

/// <summary>Pages through a delimited document while editing the original workspace buffer.</summary>
internal sealed class TableEditor : DockPanel
{
    /// <summary>Bounds the controls allocated per page.</summary>
    private const int MaxRows = 12;

    /// <summary>The document being edited.</summary>
    private readonly WorkspaceResource _resource;

    /// <summary>Visible page of cells.</summary>
    private readonly StackPanel _rows = new() { Spacing = 2 };

    /// <summary>Page and delimiter description.</summary>
    private readonly TextBlock _summary = new() { VerticalAlignment = VerticalAlignment.Center };

    /// <summary>The backward navigation action.</summary>
    private readonly Button _previous = ButtonPresentation.Create("Previous", "Glyph-chevron-left");

    /// <summary>The forward navigation action.</summary>
    private readonly Button _next = ButtonPresentation.Create("Next", "Glyph-chevron-right");

    /// <summary>The current parse snapshot.</summary>
    private DelimitedTable _table;

    /// <summary>First row displayed on this page.</summary>
    private int _start;

    /// <summary>Initializes a new instance of the <see cref="TableEditor"/> class.</summary>
    /// <param name="resource">The editable source.</param>
    internal TableEditor(WorkspaceResource resource)
    {
        const int spacing = 6;
        const int bottom = 4;
        _resource = resource;
        _table = DelimitedTable.Parse(resource.Text, resource.Tab.Target);
        _previous.Click += (_, _) => ShowPage(_start - PageSize);
        _next.Click += (_, _) => ShowPage(_start + PageSize);
        _previous.Classes.Add("small");
        _next.Classes.Add("small");
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing, Margin = new(0, 0, 0, bottom), Children = { _previous, _next, _summary } };
        SetDock(bar, Dock.Top);
        Children.Add(bar);
        Children.Add(new ScrollViewer { Content = _rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto });
        ShowPage(0);
    }

    /// <summary>Gets the row count that fits within the control budget.</summary>
    private int PageSize
    {
        get
        {
            const int budget = 256;
            return Math.Min(MaxRows, budget / Math.Max(1, _table.Columns));
        }
    }

    /// <summary>Builds only one page at a time.</summary>
    /// <param name="start">First visible row.</param>
    private void ShowPage(int start)
    {
        const int cellGap = 2;
        const int labelWidth = 44;
        _start = start;
        var end = Math.Min(_start + PageSize, _table.Rows);
        _previous.IsEnabled = _start > 0;
        _next.IsEnabled = end < _table.Rows;
        var separator = _table.Delimiter == '\t' ? "Tab" : $"“{_table.Delimiter}”";
        _summary.Text = $"Rows {_start + 1}–{end} of {_table.Rows}  ·  {_table.Columns} columns  ·  {separator}";
        _rows.Children.Clear();
        for (var row = _start; row < end; row++)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = cellGap };
            line.Children.Add(new TextBlock { Text = $"{row + 1}", Width = labelWidth, VerticalAlignment = VerticalAlignment.Center });
            for (var column = 0; column < _table.Columns; column++)
            {
                line.Children.Add(Cell(row, column));
            }

            _rows.Children.Add(line);
        }
    }

    /// <summary>Creates a plain text cell. Formulas are never evaluated.</summary>
    /// <param name="row">The source row.</param>
    /// <param name="column">The source column.</param>
    /// <returns>The editor.</returns>
    private TextBox Cell(int row, int column)
    {
        const int width = 154;
        const int maxHeight = 100;
        var box = new TextBox { Text = _table.Get(row, column), IsReadOnly = _resource.ReadOnly, Width = width, MaxHeight = maxHeight, AcceptsReturn = true };
        AutomationProperties.SetName(box, $"Row {row + 1}, column {column + 1}");
        box.TextChanging += (_, _) => Update(box, row, column);
        return box;
    }

    /// <summary>Reparses the revised snapshot before updating the editor buffer.</summary>
    /// <param name="box">The edited cell.</param>
    /// <param name="row">The source row.</param>
    /// <param name="column">The source column.</param>
    private void Update(TextBox box, int row, int column)
    {
        var before = _table.Get(row, column);
        var value = box.Text ?? string.Empty;
        if (before == value)
        {
            return;
        }

        try
        {
            if (_resource.ReadOnly)
            {
                box.Text = before;
                _summary.Text = "Write access is required.";
                return;
            }

            var text = _table.Replace(row, column, value);
            var updated = DelimitedTable.Parse(text, _resource.Tab.Target);
            if (updated.Delimiter != _table.Delimiter || updated.Get(row, column) != value)
            {
                box.Text = before;
                _summary.Text = "Edit in Source to change the delimiter.";
                return;
            }

            _table = updated;
            _resource.Text = text;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            box.Text = before;
            _summary.Text = error.Message;
        }
    }
}
