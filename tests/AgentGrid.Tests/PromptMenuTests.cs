// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises real prompt input and suggestions in an isolated Master.</summary>
[NotInParallel]
internal sealed class PromptMenuTests
{
    /// <summary>Editor identifier.</summary>
    private const string Editor = "PromptBox";

    /// <summary>Prompt suggestion list.</summary>
    private const string Choices = "MentionList";

    /// <summary>Prompt suggestion popup.</summary>
    private const string PopupName = "MentionPopup";

    /// <summary>Web destination with a query and fragment.</summary>
    private const string Address = "https://example.org/docs?q=task#section";

    /// <summary>Committed text may arrive together or before the dispatcher processes the at sign.</summary>
    /// <param name="together">Whether the query arrives as a single input event.</param>
    /// <returns>The keyboard interaction.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FastQuery(bool together) => RunAsync(async (main, window, view) =>
    {
        var popup = view.FindControl<Popup>(PopupName)!;
        var list = view.FindControl<ListBox>(Choices)!;
        if (together)
        {
            window.KeyTextInput("Review @plan");
        }
        else
        {
            window.KeyTextInput("Review ");
            window.KeyTextInput("@");
            window.KeyTextInput("plan");
        }

        Dispatcher.UIThread.RunJobs();
        await Assert.That(popup.IsOpen).IsTrue();
        await Assert.That((list.SelectedItem as PromptChoice)?.Name).IsEqualTo("Plan");
        Press(window, Key.Tab);
        await Assert.That(main.Composer.Prompt).StartsWith("Review Draft a step-by-step plan");
        await Assert.That(main.Selected).IsNull();
    });

    /// <summary>Search, cancel and choose without accidentally sending a turn.</summary>
    /// <returns>The interaction.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task KeyboardSuggestions() => RunAsync(static async (main, window, view) =>
    {
        var editor = view.FindControl<TextBox>(Editor)!;
        var popup = view.FindControl<Popup>(PopupName)!;
        var list = view.FindControl<ListBox>(Choices)!;
        Type(window, "me");
        Type(window, "@");
        await Assert.That(popup.IsOpen).IsFalse();
        Type(window, "example.org ");
        Type(window, "@");
        await Assert.That(popup.IsOpen).IsTrue();
        await Assert.That(editor.IsFocused).IsTrue();
        await Pictures.SaveAsync(window, "prompt-mentions");
        Press(window, Key.Down);
        await Assert.That(list.SelectedIndex).IsEqualTo(1);
        Press(window, Key.Escape);
        await Assert.That(popup.IsOpen).IsFalse();
        await Assert.That(editor.Text).IsEqualTo("me@example.org @");
        const string Sentence = "Before after";
        main.Composer.Prompt = Sentence;
        editor.CaretIndex = "Before ".Length;
        Type(window, "@");
        Type(window, "goa");
        await Assert.That((list.SelectedItem as PromptChoice)?.Name).IsEqualTo("Goal");
        Press(window, Key.Enter);
        await Assert.That(main.Composer.IsGoal).IsTrue();
        await Assert.That(main.Composer.Prompt).IsEqualTo(Sentence);
        await Assert.That(main.Selected).IsNull();
        Type(window, "@");
        Type(window, "review-code");
        Press(window, Key.Tab);
        await Assert.That(main.Composer.HasTools).IsTrue();
        await Assert.That(main.Composer.Prompt).IsEqualTo(Sentence);
    });

    /// <summary>Rendered options respond to pointer clicks in the popup.</summary>
    /// <returns>The interaction.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task MouseSuggestions() => RunAsync(static async (main, window, view) =>
    {
        Type(window, "@");
        Type(window, "plan");
        var list = view.FindControl<ListBox>(Choices)!;
        window.UpdateLayout();
        var row = list.ContainerFromIndex(0)!;
        var point = row.TranslatePoint(new Rect(row.Bounds.Size).Center, window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        await Assert.That(main.Composer.Prompt).StartsWith("Draft a step-by-step plan");
        await Assert.That(main.Selected).IsNull();
    });

    /// <summary>Single web URLs become Markdown without disrupting code, existing syntax or long drafts.</summary>
    /// <returns>The interaction.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ClipboardLinks() => RunAsync(static async (main, window, view) =>
    {
        const int LongPaste = 9000;
        var editor = view.FindControl<TextBox>(Editor)!;
        var clipboard = window.Clipboard!;
        await clipboard.SetTextAsync(Address);
        await view.PasteAsync();
        await Assert.That(main.Composer.Prompt).IsEqualTo($"<{Address}>");
        main.Composer.Prompt = "Read the guide";
        editor.SelectionStart = "Read ".Length;
        editor.SelectionEnd = main.Composer.Prompt.Length;
        await view.PasteAsync();
        await Assert.That(main.Composer.Prompt).IsEqualTo($"Read [the guide]({Address})");
        main.Composer.Prompt = "```cs\n\n```";
        editor.CaretIndex = "```cs\n".Length;
        await view.PasteAsync();
        await Assert.That(main.Composer.Prompt).IsEqualTo($"```cs\n{Address}\n```");
        var markdown = $"# Review\n\n[the guide]({Address})\n\n{new string('x', LongPaste)}";
        editor.SelectAll();
        await clipboard.SetTextAsync(markdown);
        await view.PasteAsync();
        await Assert.That(main.Composer.Prompt).IsEqualTo(markdown);
        await Assert.That(main.Composer.Attachments.Count).IsEqualTo(0);
    });

    /// <summary>Escaped brackets in selected link text survive both insertion and rendering.</summary>
    /// <returns>The interaction.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LinkLabel() => RunAsync(static async (main, window, view) =>
    {
        const string Label = "a](b";
        main.Composer.Prompt = Label;
        view.FindControl<TextBox>(Editor)!.SelectAll();
        await window.Clipboard!.SetTextAsync(Address);
        await view.PasteAsync();
        await Assert.That(main.Composer.Prompt).IsEqualTo($"[a\\](b]({Address})");
        var label = new System.Text.StringBuilder();
        foreach (var span in MarkdownInlines.Read(main.Composer.Prompt))
        {
            await Assert.That(span.Link).IsEqualTo(Address);
            _ = label.Append(span.Text);
        }

        await Assert.That(label.ToString()).IsEqualTo(Label);
    });

    /// <summary>Large drafts preserve literal URL pastes in code and format subsequent prose.</summary>
    /// <returns>The insertion checks.</returns>
    [Test]
    internal async Task LongCodeContext()
    {
        const int LargeDraft = 200_001;
        var code = $"~~~text\n{new string('x', LargeDraft)}\n";
        await Assert.That(PromptMarkdown.IsLiteral(code, "\n~~~")).IsTrue();
        await Assert.That(PromptMarkdown.IsLiteral($"{code}~~~\nSee ", string.Empty)).IsFalse();
        await Assert.That(PromptMarkdown.IsLiteral("Inline `", "`")).IsTrue();
    }

    /// <summary>Exercises live styling and the transcript after sending to a private test node.</summary>
    /// <returns>The interaction.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SendMarkdown() => RunAsync(static async (main, window, view) =>
    {
        const string Source = "# Review the release\n\n- Run **unit tests** and check `README.md`\n- Read the notes at ";
        Type(window, Source);
        await window.Clipboard!.SetTextAsync(Address);
        await view.PasteAsync();
        await Assert.That(main.Composer.Prompt).IsEqualTo($"{Source}<{Address}>");
        await Pictures.SaveAsync(window, "prompt-inline");
        await main.SendAsync();
        await Wait.UntilAsync(() => main.Selected is { IsActive: false });
        await Pictures.SaveAsync(window, "prompt-transcript");
        await Assert.That(main.Composer.Prompt).IsEmpty();
    });

    /// <summary>Opens the Master with a connected test provider.</summary>
    /// <param name="check">User actions.</param>
    /// <returns>The test.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task RunAsync(Func<MainViewModel, MainWindow, ComposerView, Task> check) => HeadlessApp.RunAsync(async () =>
    {
        await using var node = new TestNode("Studio", new SkillInfo("review-code", string.Empty));
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint)
        {
            Access = new FakeAccess(),
            Tailnet = new FakeTailnet(),
            Startup = new FakeStartup(),
            LoadRegistry = RegistrySample.LoadAsync,
        };
        await using var main = new MainViewModel(new(folder.Path), new(), themes, local, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Wait.UntilAsync(() => main.Settings.Nodes.Count > 0 && main.Settings.Nodes[0].IsReady);
            var view = window.FindControl<ComposerView>("Composer")!;
            window.UpdateLayout();
            _ = view.FindControl<TextBox>(Editor)!.Focus();
            await check(main, window, view);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Types into the active control and completes input processing.</summary>
    /// <param name="window">The Master.</param>
    /// <param name="text">The committed text.</param>
    private static void Type(Window window, string text)
    {
        window.KeyTextInput(text);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    /// <summary>Presses a navigation key.</summary>
    /// <param name="window">The Master.</param>
    /// <param name="key">The command.</param>
    private static void Press(Window window, Key key)
    {
        window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }
}
