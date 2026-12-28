// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;

namespace AgentGrid.Tests;

/// <summary>Verifies native layout, source access and inherited rendering preferences.</summary>
[NotInParallel]
internal sealed class MathViewTests
{
    /// <summary>Expressions render inline and in display mode with exact selectable source.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LayoutAndSource() => HeadlessApp.RunAsync(static async () =>
    {
        const string source = @"A $x^2$ term. $$\frac{1}{\sqrt{2}}$$";
        var view = new MathView { Text = source };
        view.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        const int documentAndSource = 2;
        await Assert.That(view.Children.Count).IsEqualTo(documentAndSource);
        var block = (MathView)((MarkdownView)view.Children[0]).Children[0];
        var paragraph = (TextBlock)block.Children[0];
        await Assert.That(paragraph.Inlines![1] is InlineUIContainer).IsTrue();
        var display = (ScrollViewer)block.Children[1];
        await Assert.That(AutomationProperties.GetName((Control)display.Content!)).Contains("frac");
        var alternative = (SelectableTextBlock)((Expander)view.Children[1]).Content!;
        await Assert.That(alternative.Text).IsEqualTo(source);
    });

    /// <summary>The application setting updates existing descendants without disabling interaction.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PreferenceIsInherited() => HeadlessApp.RunAsync(static async () =>
    {
        var view = new MathView { Text = "$x$" };
        var root = new StackPanel { Children = { view } };
        MathView.SetRenderMath(root, false);
        await Assert.That(MathView.GetRenderMath(view)).IsFalse();
        await Assert.That(view.Children[0] is MarkdownView).IsTrue();
        await Assert.That(view.IsEnabled).IsTrue();
        MathView.SetRenderMath(root, true);
        await Assert.That(view.Children[^1] is Expander).IsTrue();
        view.Text = "$x";
        await Assert.That(view.Children[0] is MarkdownView).IsTrue();
    });

    /// <summary>User and code entries preserve literal source.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task UnformattedIsLiteral() => HeadlessApp.RunAsync(static async () =>
    {
        var view = new MathView { Text = "$x$", IsFormatted = false };
        await Assert.That(view.Children.Count).IsEqualTo(1);
        await Assert.That(((MarkdownView)view.Children[0]).IsFormatted).IsFalse();
    });

    /// <summary>Mathematics composes with Markdown block structures and real link controls.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task MarkdownIsPreserved() => HeadlessApp.RunAsync(static async () =>
    {
        const string source = "# Heading $x$\n\n- Item $y$\n\n> Quote $z$\n\n[A link](https://example.com) $a$";
        var view = new MathView { Text = source };
        var markdown = (MarkdownView)view.Children[0];
        await Assert.That(markdown.Children[0].Classes.Contains("heading")).IsTrue();
        await Assert.That(markdown.Children[1] is Grid).IsTrue();
        await Assert.That(markdown.Children[2] is Border).IsTrue();
        var paragraph = (TextBlock)((MathView)markdown.Children[^1]).Children[0];
        var link = (InlineUIContainer)paragraph.Inlines![0];
        await Assert.That(link.Child is RichText).IsTrue();
    });
}
