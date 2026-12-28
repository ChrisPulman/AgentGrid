// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace AgentGrid.App.Views;

/// <summary>Composes native, theme-aware mathematical layouts.</summary>
internal static class MathLayout
{
    /// <summary>The fraction font scale.</summary>
    private const double FractionScale = 0.9;

    /// <summary>The script font scale.</summary>
    private const double ScriptScale = 0.7;

    /// <summary>The script baseline displacement.</summary>
    private const double ScriptOffset = 0.3;

    /// <summary>The root glyph scale.</summary>
    private const double RootScale = 1.25;

    /// <summary>The rule padding.</summary>
    private const double RuleGap = 2;

    /// <summary>The horizontal fraction padding.</summary>
    private const double FractionGap = 3;

    /// <summary>Creates a visual tree from a bounded expression.</summary>
    /// <param name="node">The parsed expression.</param>
    /// <param name="size">The font size.</param>
    /// <returns>The native layout.</returns>
    internal static Control Create(MathNode node, double size) => node.Kind switch
    {
        MathKind.Fraction => Fraction(node, size),
        MathKind.Root => Root(node, size),
        MathKind.Superscript => Script(node, size, upper: true),
        MathKind.Subscript => Script(node, size, upper: false),
        MathKind.Row => Row(node, size),
        _ => new TextBlock { Text = node.Text, FontSize = size, VerticalAlignment = VerticalAlignment.Center },
    };

    /// <summary>Creates a horizontal mathematical row.</summary>
    /// <param name="node">The row.</param>
    /// <param name="size">The font size.</param>
    /// <returns>The row layout.</returns>
    private static StackPanel Row(MathNode node, double size)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var child in node.Children)
        {
            panel.Children.Add(Create(child, size));
        }

        return panel;
    }

    /// <summary>Creates a stacked fraction with a theme-aware rule.</summary>
    /// <param name="node">The fraction.</param>
    /// <param name="size">The font size.</param>
    /// <returns>The fraction layout.</returns>
    private static StackPanel Fraction(MathNode node, double size)
    {
        var numerator = Create(node.Children[0], size * FractionScale);
        var denominator = Create(node.Children[1], size * FractionScale);
        numerator.HorizontalAlignment = HorizontalAlignment.Center;
        denominator.HorizontalAlignment = HorizontalAlignment.Center;
        var rule = new Border { BorderThickness = new(0, 1, 0, 0), Margin = new(0, RuleGap) };
        _ = rule.Bind(Border.BorderBrushProperty, rule.GetObservable(TextBlock.ForegroundProperty));
        return new StackPanel { Margin = new(FractionGap, 0), Children = { numerator, rule, denominator } };
    }

    /// <summary>Creates a root sign and overbar.</summary>
    /// <param name="node">The root.</param>
    /// <param name="size">The font size.</param>
    /// <returns>The root layout.</returns>
    private static StackPanel Root(MathNode node, double size)
    {
        var radicand = new Border { Child = Create(node.Children[0], size), BorderThickness = new(0, 1, 0, 0), Padding = new(RuleGap, 1) };
        _ = radicand.Bind(Border.BorderBrushProperty, radicand.GetObservable(TextBlock.ForegroundProperty));
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = "√", FontSize = size * RootScale }, radicand } };
    }

    /// <summary>Creates a raised or lowered operand.</summary>
    /// <param name="node">The script.</param>
    /// <param name="size">The font size.</param>
    /// <param name="upper">Whether the script is raised.</param>
    /// <returns>The script layout.</returns>
    private static StackPanel Script(MathNode node, double size, bool upper)
    {
        var basis = Create(node.Children[0], size);
        var script = Create(node.Children[1], size * ScriptScale);
        basis.Margin = upper ? new(0, size * ScriptOffset, 0, 0) : new(0, 0, 0, size * ScriptOffset);
        script.VerticalAlignment = upper ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { basis, script } };
    }
}
