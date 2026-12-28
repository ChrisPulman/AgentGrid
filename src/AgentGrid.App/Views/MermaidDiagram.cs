// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;

namespace AgentGrid.App.Views;

/// <summary>Renders a bounded Mermaid flowchart entirely with native inert Avalonia controls.</summary>
internal static class MermaidDiagram
{
    /// <summary>The connector stroke width.</summary>
    private const double StrokeWidth = 2;

    /// <summary>The arrowhead length.</summary>
    private const double ArrowLength = 10;

    /// <summary>The arrowhead half width.</summary>
    private const double ArrowWidth = 5;

    /// <summary>The maximum label width.</summary>
    private const double LabelWidth = 112;

    /// <summary>The maximum displayed lines in a node label.</summary>
    private const int LabelLines = 3;

    /// <summary>The theme resource used by connections.</summary>
    private const string ConnectorBrush = "QuietBrush";

    /// <summary>The divisor used for centers and half sizes.</summary>
    private const double HalfDivisor = 2;

    /// <summary>The horizontal edge label padding.</summary>
    private const double LabelHorizontalPadding = 4;

    /// <summary>The vertical edge label padding.</summary>
    private const double LabelVerticalPadding = 2;

    /// <summary>Creates a native labeled flowchart with scrolling for large layouts.</summary>
    /// <param name="source">The Mermaid flowchart source.</param>
    /// <returns>The self-contained inert native diagram.</returns>
    /// <exception cref="IOException">The source exceeds the supported size or syntax.</exception>
    internal static Control Render(string source)
    {
        var graph = MermaidGraph.Parse(source);
        var layout = new MermaidLayout(graph);
        var canvas = new Canvas { Width = layout.Width, Height = layout.Height };
        foreach (var edge in graph.Edges)
        {
            Edge(canvas, layout, edge);
        }

        foreach (var node in graph.Nodes)
        {
            var view = Node(node);
            var position = layout.Positions[node.Id];
            Canvas.SetLeft(view, position.X);
            Canvas.SetTop(view, position.Y);
            canvas.Children.Add(view);
        }

        AutomationProperties.SetName(canvas, $"Flowchart with {graph.Nodes.Count} nodes and {graph.Edges.Count} connections");
        return new ScrollViewer { Content = canvas, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    /// <summary>Creates a literal node with a theme-aware outline and background.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The bounded node control.</returns>
    private static Grid Node(MermaidNode node)
    {
        var grid = new Grid { Width = MermaidLayout.NodeWidth, Height = MermaidLayout.NodeHeight };
        Shape shape = node.Shape switch
        {
            "decision" => new Polygon
            {
                Points = [new(MermaidLayout.NodeWidth / HalfDivisor, 0), new(MermaidLayout.NodeWidth, MermaidLayout.NodeHeight / HalfDivisor),
                    new(MermaidLayout.NodeWidth / HalfDivisor, MermaidLayout.NodeHeight), new(0, MermaidLayout.NodeHeight / HalfDivisor)],
            },
            "circle" => new Ellipse(),
            _ => new Rectangle { RadiusX = node.Shape == "round" ? ArrowLength : 0, RadiusY = node.Shape == "round" ? ArrowLength : 0 },
        };
        shape.StrokeThickness = StrokeWidth;
        shape[!Shape.StrokeProperty] = new DynamicResourceExtension("AccentBrush");
        shape[!Shape.FillProperty] = new DynamicResourceExtension("PanelBrush");
        grid.Children.Add(shape);
        grid.Children.Add(new TextBlock
        {
            Text = node.Label,
            MaxWidth = LabelWidth,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = LabelLines,
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });
        ToolTip.SetTip(grid, node.Label);
        AutomationProperties.SetName(grid, node.Label);
        return grid;
    }

    /// <summary>Draws a labeled directional connection using native shapes.</summary>
    /// <param name="canvas">The canvas.</param>
    /// <param name="layout">The node positions.</param>
    /// <param name="edge">The connection.</param>
    private static void Edge(Canvas canvas, MermaidLayout layout, MermaidEdge edge)
    {
        var start = Center(layout.Positions[edge.From]);
        var end = Center(layout.Positions[edge.To]);
        var vector = new Vector(end.X - start.X, end.Y - start.Y);
        if (vector.Length < 1)
        {
            SelfEdge(canvas, start, edge);
            return;
        }

        var unit = vector / vector.Length;
        var scale = Math.Min(
            MermaidLayout.NodeWidth / (HalfDivisor * Math.Max(Math.Abs(unit.X), double.Epsilon)),
            MermaidLayout.NodeHeight / (HalfDivisor * Math.Max(Math.Abs(unit.Y), double.Epsilon)));
        start += unit * scale;
        end -= unit * scale;
        var line = new Line { StartPoint = start, EndPoint = end, StrokeThickness = StrokeWidth };
        line[!Shape.StrokeProperty] = new DynamicResourceExtension(ConnectorBrush);
        AutomationProperties.SetName(line, $"{edge.From} to {edge.To}: {edge.Label}");
        canvas.Children.Add(line);
        if (edge.Arrow)
        {
            Arrow(canvas, end, unit);
        }

        Label(canvas, edge.Label, new((start.X + end.X) / HalfDivisor, (start.Y + end.Y) / HalfDivisor));
    }

    /// <summary>Draws an arrowhead at a connector endpoint.</summary>
    /// <param name="canvas">The canvas.</param>
    /// <param name="point">The endpoint.</param>
    /// <param name="unit">The connector direction.</param>
    private static void Arrow(Canvas canvas, Point point, Vector unit)
    {
        var normal = new Vector(-unit.Y, unit.X) * ArrowWidth;
        var tail = point - (unit * ArrowLength);
        var arrow = new Polygon { Points = [point, tail + normal, tail - normal] };
        arrow[!Shape.FillProperty] = new DynamicResourceExtension(ConnectorBrush);
        canvas.Children.Add(arrow);
    }

    /// <summary>Draws an explicit loop beside a self-referencing node.</summary>
    /// <param name="canvas">The canvas.</param>
    /// <param name="center">The node center.</param>
    /// <param name="edge">The loop.</param>
    private static void SelfEdge(Canvas canvas, Point center, MermaidEdge edge)
    {
        var loop = new Polyline
        {
            Points =
            [
                new(center.X, center.Y - (MermaidLayout.NodeHeight / HalfDivisor)),
                new(center.X, center.Y - MermaidLayout.NodeHeight),
                new(center.X + MermaidLayout.NodeWidth, center.Y - MermaidLayout.NodeHeight),
                new(center.X + MermaidLayout.NodeWidth, center.Y),
                new(center.X + (MermaidLayout.NodeWidth / HalfDivisor), center.Y),
            ],
            StrokeThickness = StrokeWidth,
        };
        loop[!Shape.StrokeProperty] = new DynamicResourceExtension(ConnectorBrush);
        canvas.Children.Add(loop);
        if (edge.Arrow)
        {
            Arrow(canvas, new(center.X + (MermaidLayout.NodeWidth / HalfDivisor), center.Y), new(-1, 0));
        }

        Label(canvas, edge.Label, new(center.X + MermaidLayout.NodeWidth, center.Y - MermaidLayout.NodeHeight));
    }

    /// <summary>Adds a literal edge label over its connector.</summary>
    /// <param name="canvas">The canvas.</param>
    /// <param name="text">The label.</param>
    /// <param name="point">The label center.</param>
    private static void Label(Canvas canvas, string text, Point point)
    {
        if (text.Length == 0)
        {
            return;
        }

        var label = new Border { Padding = new(LabelHorizontalPadding, LabelVerticalPadding), MaxWidth = LabelWidth, Child = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } };
        label[!Border.BackgroundProperty] = new DynamicResourceExtension("PanelBrush");
        Canvas.SetLeft(label, point.X - (LabelWidth / HalfDivisor));
        Canvas.SetTop(label, point.Y);
        canvas.Children.Add(label);
    }

    /// <summary>Gets the center of a node rectangle.</summary>
    /// <param name="position">The top-left point.</param>
    /// <returns>The center.</returns>
    private static Point Center(Point position) => new(position.X + (MermaidLayout.NodeWidth / HalfDivisor), position.Y + (MermaidLayout.NodeHeight / HalfDivisor));
}
