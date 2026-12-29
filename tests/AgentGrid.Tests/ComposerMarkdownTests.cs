// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Verifies inline Markdown styling in the editable composer.</summary>
[NotInParallel]
internal sealed class ComposerMarkdownTests
{
    /// <summary>The ordinary test window width.</summary>
    private const int Width = 460;

    /// <summary>The test window height.</summary>
    private const int Height = 600;

    /// <summary>The narrow window width used to force wrapping.</summary>
    private const int NarrowWidth = 360;

    /// <summary>The number of repeated phrases used to force wrapping.</summary>
    private const int Repetitions = 10;

    /// <summary>Real typing acquires formatting without changing source, selection, copy or undo.</summary>
    /// <param name="dark">Whether to exercise the dark palette.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task TypingFormatsNativeDraft(bool dark) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, dark ? ThemeChoice.Dark : ThemeChoice.Light);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var view = new ComposerView { DataContext = main };
        var window = new Window { Content = view, Width = Width, Height = Height, RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light };
        window.Show();
        try
        {
            var prompt = view.FindControl<TextBox>("PromptBox")!;
            _ = prompt.Focus();
            window.KeyTextInput("# Heading\n**bold");
            window.KeyTextInput("** and *italic* with `code` and [link](https://example.test)");
            window.UpdateLayout();
            const string source = "# Heading\n**bold** and *italic* with `code` and [link](https://example.test)";
            await Assert.That(main.Composer.Prompt).IsEqualTo(source);
            var presenter = Presenter(prompt)!;
            await Assert.That(presenter.Text).IsEqualTo(source);
            await AssertFormattingAsync(presenter);
            prompt.SelectionStart = source.IndexOf("bold", StringComparison.Ordinal);
            prompt.SelectionEnd = prompt.SelectionStart + "bold".Length;
            window.UpdateLayout();
            await Assert.That(prompt.SelectedText).IsEqualTo("bold");
            prompt.Copy();
            await Assert.That(await window.Clipboard!.TryGetTextAsync()).IsEqualTo("bold");
            window.KeyTextInput("replacement");
            await Assert.That(main.Composer.Prompt).Contains("**replacement**");
            prompt.Undo();
            await Assert.That(main.Composer.Prompt).IsEqualTo(source);
            await Assert.That(main.Selected).IsNull();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Source coordinates include escaped marks, Unicode, block markers and literal fences.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task FormattingRetainsExactSourceOffsets()
    {
        const string source = "# Heading\n- **bold** and *italic* 😀\n1. [link](https://example.test)\n> quote\n```cs\n**literal**\n```\n\\*plain*";
        var formats = PromptMarkdown.Read(source);
        await Assert.That(formats.Length).IsEqualTo(source.Length);
        await Assert.That(formats[0]).IsEqualTo(PromptFormat.Muted);
        await Assert.That(formats[source.IndexOf("Heading", StringComparison.Ordinal)] & PromptFormat.Heading).IsEqualTo(PromptFormat.Heading);
        await Assert.That(formats[source.IndexOf("bold", StringComparison.Ordinal)] & PromptFormat.Bold).IsEqualTo(PromptFormat.Bold);
        await Assert.That(formats[source.IndexOf("italic", StringComparison.Ordinal)] & PromptFormat.Italic).IsEqualTo(PromptFormat.Italic);
        await Assert.That(formats[source.IndexOf("link", StringComparison.Ordinal)] & PromptFormat.Link).IsEqualTo(PromptFormat.Link);
        await Assert.That(formats[source.IndexOf("**literal**", StringComparison.Ordinal)]).IsEqualTo(PromptFormat.Code);
        await Assert.That(formats[source.IndexOf("plain", StringComparison.Ordinal)]).IsEqualTo(PromptFormat.None);
    }

    /// <summary>Wrapped source keeps native line hit testing and selection at raw offsets.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FormattedDraftWrapsAndSelectsNativeSource() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var view = new ComposerView { DataContext = main };
        var window = new Window { Content = view, Width = NarrowWidth, Height = Height };
        window.Show();
        try
        {
            var prompt = view.FindControl<TextBox>("PromptBox")!;
            _ = prompt.Focus();
            var builder = new StringBuilder();
            for (var index = 0; index < Repetitions; index++)
            {
                _ = builder.Append("**bold** with ordinary words and `code` ");
            }

            var source = builder.ToString();
            window.KeyTextInput(source);
            window.UpdateLayout();
            var presenter = Presenter(prompt)!;
            await Assert.That(presenter.TextLayout.TextLines.Count).IsGreaterThan(1);
            prompt.SelectAll();
            window.UpdateLayout();
            await Assert.That(prompt.SelectedText).IsEqualTo(source);
            await Assert.That(presenter.SelectionEnd).IsEqualTo(source.Length);
            prompt.Copy();
            await Assert.That(await window.Clipboard!.TryGetTextAsync()).IsEqualTo(source);
            await Assert.That(main.Composer.Prompt).IsEqualTo(source);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Finds the source-preserving presenter in the native editor template.</summary>
    /// <param name="box">The prompt editor.</param>
    /// <returns>The formatted presenter.</returns>
    private static PromptPresenter? Presenter(TextBox box)
    {
        foreach (var child in box.GetVisualDescendants())
        {
            if (child is PromptPresenter presenter)
            {
                return presenter;
            }
        }

        return null;
    }

    /// <summary>Checks visible font and color formatting in the native text layout.</summary>
    /// <param name="presenter">The editable Markdown presenter.</param>
    /// <returns>The test assertion task.</returns>
    private static async Task AssertFormattingAsync(PromptPresenter presenter)
    {
        var heading = false;
        var bold = false;
        var italic = false;
        var colored = false;
        foreach (var line in presenter.TextLayout.TextLines)
        {
            foreach (var run in line.TextRuns)
            {
                var properties = run.Properties!;
                heading |= properties.FontRenderingEmSize > presenter.FontSize;
                bold |= properties.Typeface.Weight == FontWeight.Bold;
                italic |= properties.Typeface.Style == FontStyle.Italic;
                colored |= properties.ForegroundBrush != presenter.Foreground;
            }
        }

        await Assert.That(heading).IsTrue();
        await Assert.That(bold).IsTrue();
        await Assert.That(italic).IsTrue();
        await Assert.That(colored).IsTrue();
    }
}
