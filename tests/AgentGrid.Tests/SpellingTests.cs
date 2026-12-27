// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Tests the spell check of the prompt.</summary>
[NotInParallel]
internal sealed class SpellingTests
{
    /// <summary>A text with two mistakes.</summary>
    private const string Text = "Please chekc the gird";

    /// <summary>The first mistake.</summary>
    private const string Wrong = "chekc";

    /// <summary>Only words of a language are checked.</summary>
    /// <param name="text">The text.</param>
    /// <param name="expected">The words.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("Fix it, please!", "Fix it please")]
    [Arguments("See https://example.com/pagge and me@example.com now", "See and now")]
    [Arguments(@"Open C:\Projcts\Demo or src/mian.cs or readme.txt", "Open or or")]
    [Arguments("Run `dotnt bild now` again", "Run again")]
    [Arguments("The HTTP client uses OnPropertyChanged x2 in _field", "The client uses in")]
    [Arguments("Don't use --forse, it’s bad", "Don't use it’s bad")]
    [Arguments("well-knwon (übel) 'quoted'", "well knwon übel quoted")]
    [Arguments("a I", "")]
    internal async Task WordsAreFound(string text, string expected)
    {
        var words = new List<string>();
        foreach (var word in WordReader.Read(text))
        {
            words.Add(text.Substring(word.Start, word.Length));
        }

        await Assert.That(string.Join(' ', words)).IsEqualTo(expected);
    }

    /// <summary>Each Linux system gets its own command, with the dictionary of the user.</summary>
    /// <param name="system">What the system says about itself.</param>
    /// <param name="language">The language of the user.</param>
    /// <param name="expected">The command, or an empty string.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("NAME=Ubuntu\nID=ubuntu\nID_LIKE=debian\n", "en-GB", "sudo apt install hunspell hunspell-en-gb")]
    [Arguments("ID=linuxmint\nID_LIKE=\"ubuntu debian\"\n", "fr-FR", "sudo apt install hunspell hunspell-fr")]
    [Arguments("ID=debian\n", "de-DE", "sudo apt install hunspell hunspell-de-de")]
    [Arguments("ID=fedora\n", "en-GB", "sudo dnf install hunspell hunspell-en-GB")]
    [Arguments("ID=arch\n", "C", "sudo pacman -S hunspell hunspell-en_us")]
    [Arguments("ID=manjaro\nID_LIKE=arch\n", "es-ES", "sudo pacman -S hunspell hunspell-es_any")]
    [Arguments("ID=\"opensuse-tumbleweed\"\nID_LIKE=\"opensuse suse\"\n", "en-US", "sudo zypper install hunspell myspell-en_US")]
    [Arguments("ID=other\n", "en-US", "")]
    internal async Task HunspellCanBeInstalled(string system, string language, string expected)
    {
        var text = HunspellAdvice.Describe(system, language);
        await Assert.That(text).Contains("Hunspell");
        await Assert.That(Advice.Read(text).Command).IsEqualTo(expected);
    }

    /// <summary>The settings ask for a missing spell checker until it is there.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MissingSpellCheckerIsShown()
    {
        ISpellingSource? source = null;
        var spelling = new SpellingViewModel(new(), static _ => { });
        spelling.Use(() => source, static () => "Install it.");
        await Assert.That(spelling.Advice).IsEmpty();
        spelling.Check();
        await Assert.That(spelling.Advice).IsEqualTo("Install it.");
        source = new FakeSpelling();
        spelling.Check();
        await Assert.That(spelling.Advice).IsEmpty();
        await Assert.That(Read(spelling, Text)).IsEqualTo("chekc gird");
    }

    /// <summary>The languages, the user's own words and the switch count.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ChoicesAreKept()
    {
        var saved = new SpellingSettings();
        var changes = 0;
        var spelling = new SpellingViewModel(saved, settings => saved = settings) { OnChanged = () => changes++ };
        await Assert.That(spelling.FindMistakes(Text, -1)).IsEmpty();
        await Assert.That(spelling.IsAvailable).IsFalse();

        // The computer has no dictionary for en-US, but one for the same language.
        spelling.Use(static () => new FakeSpelling());
        await Assert.That(Read(spelling, Text)).IsEqualTo("chekc gird");
        await Assert.That(spelling.FindMistakes(Text, Text.Length)).HasSingleItem();
        await Assert.That(spelling.Suggest(Wrong)).IsEquivalentTo(["check"]);
        spelling.Add(Wrong);
        await Assert.That(Read(spelling, Text)).IsEqualTo("gird");
        await Assert.That(saved.Words).IsEquivalentTo([Wrong]);

        await Assert.That(Read(spelling, "bitte check das")).IsEqualTo("bitte das");
        spelling.Switch(FakeSpelling.German);
        await Assert.That(Read(spelling, "bitte check das")).IsEmpty();
        await Assert.That(saved.Languages).IsEquivalentTo([FakeSpelling.English, FakeSpelling.German]);
        spelling.Switch(FakeSpelling.English);
        spelling.Switch(FakeSpelling.German);
        await Assert.That(saved.Languages).IsEquivalentTo([FakeSpelling.German]);
        await Assert.That(spelling.ListLanguages()[1]).IsEqualTo(new(FakeSpelling.German, "German", IsPicked: true));

        var before = changes;
        spelling.Toggle();
        await Assert.That((spelling.IsOn, saved.IsOn, changes)).IsEqualTo((false, false, before + 1));
        await Assert.That(spelling.FindMistakes(Text, -1)).IsEmpty();
    }

    /// <summary>The prompt marks mistakes, and its menu corrects them.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task MenuCorrects() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        main.Spelling.Use(static () => new FakeSpelling());
        var window = new MainWindow { DataContext = main };
        window.Show();
        var composer = window.FindControl<ComposerView>("Composer")!;
        var box = composer.FindControl<TextBox>("PromptBox")!;
        var check = composer.SpellCheck;
        _ = box.Focus();
        window.KeyTextInput(Text);
        await Wait.UntilAsync(() => check.Mistakes.Count == 1);
        box.CaretIndex = 0;
        await Wait.UntilAsync(() => check.Mistakes.Count > 1);
        await Pictures.SaveAsync(window, "spelling-light");

        var presenter = box.FindDescendantOfType<TextPresenter>()!;
        var letter = presenter.TextLayout.HitTestTextPosition(Text.IndexOf(Wrong, StringComparison.Ordinal) + 1);
        var point = presenter.TranslatePoint(letter.Center, window)!.Value;
        window.MouseDown(point, MouseButton.Right);
        window.MouseUp(point, MouseButton.Right);
        var menu = (MenuFlyout)box.ContextFlyout!;
        await Assert.That(menu.IsOpen).IsTrue();
        await Assert.That(ReadMenu(menu)).IsEqualTo("check|-|Add to dictionary|-|Undo|Redo|-|Cut|Copy|Paste|-|Select all|-|Turn off spell check|Spelling languages");
        await Pictures.SaveAsync(window, "spelling-menu-light");
        await Assert.That(((MenuItem)menu.Items[0]!).Bounds.Width).IsGreaterThan(0);
        menu.Hide();

        // A control can consume the release before the default context-request route.
        presenter.AddHandler(InputElement.PointerReleasedEvent, static (_, args) => args.Handled = true, RoutingStrategies.Tunnel);
        box.CaretIndex = Text.Length;
        window.MouseDown(point, MouseButton.Right);
        window.MouseUp(point, MouseButton.Right);
        await Assert.That(menu.IsOpen).IsTrue();
        await Assert.That(ReadMenu(menu)).StartsWith("check|-|Add to dictionary|");
        menu.Hide();
        Click(menu, 0);
        await Assert.That(box.Text).IsEqualTo("Please check the gird");
        box.Undo();
        await Assert.That(box.Text).IsEqualTo(Text);

        box.CaretIndex = 0;
        check.Fill();
        await Assert.That(ReadMenu(menu)).StartsWith("Undo|");
        main.Spelling.Toggle();
        await Assert.That(check.Mistakes).IsEmpty();
        window.Close();
    });

    /// <summary>The spell checker of this computer knows words, when there is one.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SystemKnowsWords()
    {
        var source = SystemSpelling.Find();
        if (source is null || Array.Find(source.Languages, static language => language.StartsWith("en", StringComparison.OrdinalIgnoreCase)) is not { } language)
        {
            // A Linux computer without a desktop has none.
            await Assert.That(OperatingSystem.IsLinux()).IsTrue();
            return;
        }

        using var dictionary = source.Open(language)!;
        await Assert.That(dictionary.IsRight("computer")).IsTrue();
        await Assert.That(dictionary.IsRight("compuetr")).IsFalse();
        await Assert.That(dictionary.Suggest("compuetr")).Contains("computer");
        await Assert.That(source.Describe(language)).IsNotEmpty();
        await Assert.That(source.Preferred).IsNotNull();
    }

    /// <summary>Reads the words with mistakes.</summary>
    /// <param name="spelling">Checks the text.</param>
    /// <param name="text">The text.</param>
    /// <returns>The words.</returns>
    private static string Read(SpellingViewModel spelling, string text)
    {
        var words = new List<string>();
        foreach (var word in spelling.FindMistakes(text, -1))
        {
            words.Add(text.Substring(word.Start, word.Length));
        }

        return string.Join(' ', words);
    }

    /// <summary>Reads the entries of a menu.</summary>
    /// <param name="menu">The menu.</param>
    /// <returns>The entries, and a hyphen for each line.</returns>
    private static string ReadMenu(MenuFlyout menu)
    {
        var titles = new List<string>();
        foreach (var item in menu.Items)
        {
            titles.Add(item switch
            {
                MenuItem { Header: TextBlock title } => title.Text!,
                MenuItem { Header: string title } => title,
                _ => "-",
            });
        }

        return string.Join('|', titles);
    }

    /// <summary>Chooses an entry of a menu.</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="index">The entry.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Click(MenuFlyout menu, int index) => ((MenuItem)menu.Items[index]!).RaiseEvent(new(MenuItem.ClickEvent));
}
