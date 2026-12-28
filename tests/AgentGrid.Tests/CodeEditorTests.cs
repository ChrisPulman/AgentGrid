// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input.Platform;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace AgentGrid.Tests;

/// <summary>Verifies source coloring without losing native document-editing behavior.</summary>
[NotInParallel]
internal sealed class CodeEditorTests
{
    /// <summary>Test value for Keyword.</summary>
    private const string Keyword = "public";

    /// <summary>The unmodified source sample.</summary>
    private const string Source = "public class Sample { string url = \"https://example.test\"; int value = 42; /* note */ }";

    /// <summary>Quoted comment markers remain one string and spans retain original offsets.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LexicalSpansPreserveSourceOffsets()
    {
        var tokens = CodeSyntax.Tokens(Source, "Sample.cs");
        var seen = new HashSet<CodeTokenKind>();
        var end = 0;
        foreach (var token in tokens)
        {
            await Assert.That(token.Start).IsGreaterThanOrEqualTo(end);
            await Assert.That(token.Start + token.Length).IsLessThanOrEqualTo(Source.Length);
            _ = seen.Add(token.Kind);
            end = token.Start + token.Length;
            if (token.Kind == CodeTokenKind.String)
            {
                await Assert.That(Source.Substring(token.Start, token.Length)).IsEqualTo("\"https://example.test\"");
            }
        }

        await Assert.That(seen.Contains(CodeTokenKind.Keyword)).IsTrue();
        await Assert.That(seen.Contains(CodeTokenKind.String)).IsTrue();
        await Assert.That(seen.Contains(CodeTokenKind.Number)).IsTrue();
        await Assert.That(seen.Contains(CodeTokenKind.Comment)).IsTrue();
    }

    /// <summary>Unknown formats and oversized documents keep their native plain-text editor.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnsupportedAndLargeFilesFallBackToPlainText()
    {
        const int overLimit = 200_001;
        await Assert.That(CodeSyntax.Tokens(Source, "notes.txt")).IsEmpty();
        await Assert.That(CodeSyntax.Tokens(Source, null)).IsEmpty();
        await Assert.That(CodeSyntax.Tokens(new('x', overLimit), "large.cs")).IsEmpty();
        await Assert.That(CodeSyntax.Tokens(string.Empty, "empty.cs")).IsEmpty();
    }

    /// <summary>Markup tags and comments can be colored without altering document characters.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MarkupUsesItsOriginalCharacterRanges()
    {
        const string markup = "<!-- note -->\n<Border Name=\"Editor\" />";
        var tokens = CodeSyntax.Tokens(markup, "View.AXAML");
        await Assert.That(tokens[0].Kind).IsEqualTo(CodeTokenKind.Comment);
        await Assert.That(markup.Substring(tokens[0].Start, tokens[0].Length)).IsEqualTo("<!-- note -->");
        await Assert.That(tokens[1].Kind).IsEqualTo(CodeTokenKind.Tag);
        await Assert.That(markup.Substring(tokens[1].Start, tokens[1].Length)).IsEqualTo("<Border");
    }

    /// <summary>Editing, undo, selection and copy remain owned by the same native TextBox in both themes.</summary>
    /// <param name="dark">Whether to use the dark palette.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task NativeEditingSurvivesColoring(bool dark) => HeadlessApp.RunAsync(async () =>
    {
        const int width = 480;
        const int height = 260;
        var editor = new CodeEditor { Text = Source, FilePath = "Sample.cs" };
        var window = new Window { Content = editor, Width = width, Height = height, RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light };
        try
        {
            window.Show();
            window.UpdateLayout();
            var box = editor.FindControl<TextBox>("Editor")!;
            var presenter = Presenter(box);
            await Assert.That(presenter).IsNotNull();
            await Assert.That(presenter!.FilePath).IsEqualTo(editor.FilePath);
            await Assert.That(presenter.TextLayout.TextLines.Count).IsGreaterThan(0);
            var runs = presenter.TextLayout.TextLines[0].TextRuns;
            await Assert.That(runs[0].Properties!.ForegroundBrush).IsNotEqualTo(presenter.Foreground);
            _ = box.Focus();
            box.CaretIndex = Source.Length;
            window.KeyTextInput(" ");
            await Assert.That(editor.Text).IsEqualTo($"{Source} ");
            box.Undo();
            await Assert.That(editor.Text).IsEqualTo(Source);
            box.SelectionStart = 0;
            box.SelectionEnd = Keyword.Length;
            await Assert.That(box.SelectedText).IsEqualTo(Keyword);
            editor.FilePath = "Sample.ts";
            await Assert.That(presenter.FilePath).IsEqualTo(editor.FilePath);
            window.UpdateLayout();
            await Assert.That(box.SelectedText).IsEqualTo(Keyword);
            await Assert.That(box.CanCopy).IsTrue();
            box.Copy();
            await Assert.That(await window.Clipboard!.TryGetTextAsync()).IsEqualTo(Keyword);
            editor.IsReadOnly = true;
            window.KeyTextInput("replacement");
            await Assert.That(editor.Text).IsEqualTo(Source);
            await Assert.That(box.IsReadOnly).IsTrue();
            await Assert.That(editor.FindControl<TextBox>("Editor")).IsSameReferenceAs(box);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Finds the native syntax presenter inside the TextBox template.</summary>
    /// <param name="box">The editor input.</param>
    /// <returns>The syntax presenter, if its template was applied.</returns>
    private static CodePresenter? Presenter(TextBox box)
    {
        foreach (var child in box.GetVisualDescendants())
        {
            if (child is CodePresenter presenter)
            {
                return presenter;
            }
        }

        return null;
    }
}
