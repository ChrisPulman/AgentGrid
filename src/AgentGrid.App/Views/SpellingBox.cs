// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AgentGrid.App.Views;

/// <summary>Checks the text of a box for spelling, and gives it a menu with suggestions.</summary>
internal sealed class SpellingBox
{
    /// <summary>How long the user has to pause before the text is checked.</summary>
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(250);

    /// <summary>The box.</summary>
    private readonly TextBox _box;

    /// <summary>Waits for a pause.</summary>
    private readonly DispatcherTimer _timer;

    /// <summary>The menu.</summary>
    private readonly MenuFlyout _menu = new();

    /// <summary>Draws the lines, once the box is shown.</summary>
    private SpellingMarks? _marks;

    /// <summary>The place in the text that the user clicked on, or a negative number.</summary>
    private int _clicked = -1;

    /// <summary>Initializes a new instance of the <see cref="SpellingBox"/> class.</summary>
    /// <param name="box">The box.</param>
    public SpellingBox(TextBox box)
    {
        _box = box;
        _timer = new(_pause, DispatcherPriority.Background, OnPause);
        _timer.Stop();

        // The flyout presenter binds to the item collection before Opening runs.
        // Populate it once so it observes the same backing list on the first right-click.
        Fill();
        box.ContextFlyout = _menu;
        box.PropertyChanged += OnBoxChanged;
        box.LostFocus += (_, _) => Check();
        box.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        box.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        _menu.Opening += (_, _) => Fill();
        _menu.Closed += (_, _) => _clicked = -1;
    }

    /// <summary>Gets or sets what knows the words.</summary>
    internal SpellingViewModel? Spelling
    {
        get;
        set
        {
            field = value;
            if (value is not null)
            {
                value.OnChanged = Check;
            }

            Check();
        }
    }

    /// <summary>Gets the words that are marked.</summary>
    internal IReadOnlyList<WordRange> Mistakes { get; private set; } = [];

    /// <summary>Checks the text now.</summary>
    internal void Check()
    {
        _timer.Stop();
        var text = _box.Text ?? string.Empty;
        Mistakes = Spelling?.FindMistakes(text, _box.IsFocused ? _box.CaretIndex : -1) ?? [];
        if (Mistakes.Count > 0 || _marks is not null)
        {
            Show();
        }
    }

    /// <summary>Writes the menu for the place that the user has chosen.</summary>
    internal void Fill()
    {
        _menu.Items.Clear();
        if (Spelling is { } spelling)
        {
            AddSuggestions(spelling);
        }

        var hasSelection = !string.IsNullOrEmpty(_box.SelectedText);
        Add("Undo", "Ctrl+Z", _box.CanUndo, _box.Undo);
        Add("Redo", "Ctrl+Y", _box.CanRedo, _box.Redo);
        AddLine();
        Add("Cut", "Ctrl+X", hasSelection, _box.Cut);
        Add("Copy", "Ctrl+C", hasSelection, _box.Copy);
        Add("Paste", "Ctrl+V", isEnabled: true, _box.Paste);
        AddLine();
        Add("Select all", "Ctrl+A", !string.IsNullOrEmpty(_box.Text), _box.SelectAll);
        if (Spelling is not { IsAvailable: true } known)
        {
            return;
        }

        AddLine();
        Add(known.IsOn ? "Turn off spell check" : "Turn on spell check", null, isEnabled: true, known.Toggle);
        AddLanguages(known);
    }

    /// <summary>Marks the place in the text that the user clicks on.</summary>
    /// <param name="sender">The box.</param>
    /// <param name="args">The click.</param>
    private void OnPressed(object? sender, PointerPressedEventArgs args)
    {
        _clicked = -1;
        if (!args.GetCurrentPoint(_box).Properties.IsRightButtonPressed || _box.FindDescendantOfType<TextPresenter>() is not { } presenter)
        {
            return;
        }

        var hit = presenter.TextLayout.HitTestPoint(args.GetPosition(presenter));
        _clicked = hit.TextPosition;
    }

    /// <summary>Opens the menu even when the text box handles the pointer release itself.</summary>
    /// <param name="sender">The box.</param>
    /// <param name="args">The release.</param>
    private void OnReleased(object? sender, PointerReleasedEventArgs args)
    {
        if (args.InitialPressMouseButton != MouseButton.Right || _menu.IsOpen)
        {
            return;
        }

        _menu.ShowAt(_box, showAtPointer: true);
        args.Handled = true;
    }

    /// <summary>Waits for a pause after a change of the text.</summary>
    /// <param name="sender">The box.</param>
    /// <param name="args">What has changed.</param>
    private void OnBoxChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property != TextBox.TextProperty && args.Property != TextBox.CaretIndexProperty)
        {
            return;
        }

        if (args.Property == TextBox.TextProperty && _marks is not null)
        {
            // The marks would stand under other words until the next check.
            _marks.Words = [];
        }

        _timer.Stop();
        _timer.Start();
    }

    /// <summary>Checks the text after a pause.</summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">The event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnPause(object? sender, EventArgs args) => Check();

    /// <summary>Draws the lines.</summary>
    private void Show()
    {
        if (_marks is null)
        {
            if (_box.FindDescendantOfType<TextPresenter>() is not { } presenter || AdornerLayer.GetAdornerLayer(presenter) is null)
            {
                return;
            }

            _marks = new(presenter) { IsHitTestVisible = false };
            AdornerLayer.SetIsClipEnabled(_marks, true);
            AdornerLayer.SetAdorner(presenter, _marks);
        }

        _marks.Words = Mistakes;
    }

    /// <summary>Offers other words for the one that the user has chosen.</summary>
    /// <param name="spelling">Knows the words.</param>
    private void AddSuggestions(SpellingViewModel spelling)
    {
        var place = _clicked < 0 ? _box.CaretIndex : _clicked;
        var text = _box.Text ?? string.Empty;
        foreach (var mistake in spelling.FindMistakes(text, -1))
        {
            if (place < mistake.Start || place > mistake.End)
            {
                continue;
            }

            var word = text.Substring(mistake.Start, mistake.Length);
            var suggestions = spelling.Suggest(word);
            foreach (var suggestion in suggestions)
            {
                Add(suggestion, null, isEnabled: true, () => Replace(mistake, suggestion));
            }

            if (suggestions.Count == 0)
            {
                Add("No suggestions", null, isEnabled: false, static () => { });
            }

            AddLine();
            Add("Add to dictionary", null, isEnabled: true, () => spelling.Add(word));
            AddLine();
            return;
        }
    }

    /// <summary>Lets the user choose the languages.</summary>
    /// <param name="spelling">Knows the languages.</param>
    private void AddLanguages(SpellingViewModel spelling)
    {
        var languages = new MenuItem { Header = "Spelling languages" };
        foreach (var language in spelling.ListLanguages())
        {
            var item = new MenuItem { Header = language.Name, ToggleType = MenuItemToggleType.CheckBox, IsChecked = language.IsPicked };
            item.Click += (_, _) => spelling.Switch(language.Language);
            _ = languages.Items.Add(item);
        }

        _ = _menu.Items.Add(languages);
    }

    /// <summary>Puts another word in the place of one. The user can undo it.</summary>
    /// <param name="place">The place of the word.</param>
    /// <param name="word">The other word.</param>
    private void Replace(WordRange place, string word)
    {
        (_box.SelectionStart, _box.SelectionEnd) = (place.Start, place.End);
        _box.SelectedText = word;
        _box.CaretIndex = place.Start + word.Length;
        _ = _box.Focus();
        Check();
    }

    /// <summary>Adds an entry to the menu.</summary>
    /// <param name="title">Its name.</param>
    /// <param name="keys">The keys that do the same, or <see langword="null"/>.</param>
    /// <param name="isEnabled">Whether it can be used now.</param>
    /// <param name="act">What it does.</param>
    private void Add(string title, string? keys, bool isEnabled, Action act)
    {
        // An underscore would mark a letter to press instead of being shown.
        var item = new MenuItem { Header = new TextBlock { Text = title }, IsEnabled = isEnabled, InputGesture = keys is null ? null : KeyGesture.Parse(keys) };
        item.Click += (_, _) => act();
        _ = _menu.Items.Add(item);
    }

    /// <summary>Adds a line to the menu.</summary>
    private void AddLine() => _ = _menu.Items.Add(new Separator());
}
