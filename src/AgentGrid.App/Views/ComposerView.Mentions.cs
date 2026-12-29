// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace AgentGrid.App.Views;

/// <summary>Offers prompt additions without moving keyboard focus out of the editor.</summary>
internal sealed partial class ComposerView
{
    /// <summary>Maximum width for readable suggestions.</summary>
    private const int MenuWidth = 640;

    /// <summary>Snapshot for the current query.</summary>
    private readonly List<PromptChoice> _choices = [];

    /// <summary>Position of the typed trigger within the raw prompt.</summary>
    private int _mentionStart = -1;

    /// <summary>Identifies edits that leave the current query.</summary>
    /// <param name="key">Pressed key.</param>
    /// <returns>Whether to dismiss suggestions.</returns>
    private static bool IsNavigation(Key key) => key is Key.Left or Key.Right or Key.Home or Key.End or Key.Delete;

    /// <summary>Selects the current live tool by provider alias.</summary>
    /// <param name="main">Current window.</param>
    /// <param name="choice">Offered tool.</param>
    private static void PickTool(MainViewModel main, ToolViewModel choice)
    {
        main.ShowTools();
        main.Composer.PickTool(choice.Names[0]);
    }

    /// <summary>Only text input starts a search. Paste and restored drafts never open it.</summary>
    private void InitializeMentions()
    {
        MentionPopup.PlacementTarget = PromptBox;
        MentionList.Tapped += OnMentionTapped;
        PromptBox.AddHandler(TextInputEvent, OnMentionInput, RoutingStrategies.Bubble, handledEventsToo: true);
        PromptBox.LostFocus += (_, _) => CloseMentions();
        PromptBox.PointerPressed += (_, _) => CloseMentions();
        PromptBox.TextChanged += (_, _) =>
        {
            if (_mentionStart >= 0)
            {
                RefreshMentions();
            }
        };
    }

    /// <summary>Recognises a standalone at sign or the start of a query.</summary>
    /// <param name="sender">Editor.</param>
    /// <param name="args">Committed input.</param>
    private void OnMentionInput(object? sender, TextInputEventArgs args)
    {
        // The editor has committed this input. A later dispatcher callback can see
        // the caret beyond the query or after the user has already pressed Tab.
        if (args.Text is { } input && input.LastIndexOf('@') is var offset && offset >= 0)
        {
            OpenMentions(PromptBox.CaretIndex - (input.Length - offset));
        }
    }

    /// <summary>Takes a fresh snapshot of actions and tools the grid advertises.</summary>
    /// <param name="index">The at sign in the committed draft.</param>
    private void OpenMentions(int index)
    {
        if (!PromptBox.IsFocused || IsLiteralPosition())
        {
            return;
        }

        if (DataContext is not MainViewModel { IsSending: false } main || PromptBox.Text is not { } text
            || (uint)index >= text.Length || text[index] != '@')
        {
            return;
        }

        if (index > 0 && !char.IsWhiteSpace(text[index - 1]))
        {
            return;
        }

        CloseMentions();
        _mentionStart = index;
        BuildChoices(main);
        MentionPopup.Width = Math.Min(MenuWidth, PromptBox.Bounds.Width);
        RefreshMentions();
    }

    /// <summary>Builds the available editor actions.</summary>
    /// <param name="main">Current host.</param>
    private void BuildChoices(MainViewModel main)
    {
        _choices.Add(new("Files", "Attach one or more files", Icon("paperclip"), () => _ = ChooseAsync()));
        _choices.Add(new("Folder", "Insert a local path", Icon("folder-open"), () => _ = ChooseFolderAsync()));
        if (main.CanReferenceProject())
        {
            _choices.Add(new("Project reference", "Choose a file or lines", Icon("folder-search"), () => OnReferenceClick(this, new())));
        }

        if (!main.Composer.IsGoal)
        {
            _choices.Add(new("Goal", "Keep working until the goal is verified", Icon("target"), () => main.Composer.IsGoal = true));
        }

        _choices.Add(new("Plan", "Insert a request for a plan", Icon("format-list-checks"), InsertPlan));
        foreach (var tool in main.ListPromptTools())
        {
            _choices.Add(new(tool.Name, tool.Detail, Icon("puzzle"), () => PickTool(main, tool), tool.Names));
        }

        Geometry? Icon(string name) => this.FindResource($"Shape-{name}") as Geometry;
    }

    /// <summary>Keeps the request editable and leaves submission to the user.</summary>
    private void InsertPlan() => PromptBox.SelectedText = "Draft a step-by-step plan and wait for approval before making changes.\n\n";

    /// <summary>Inserts the folder name without collecting its contents.</summary>
    /// <returns>The folder selection.</returns>
    private async Task ChooseFolderAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        var draft = PromptBox.Text;
        var scope = _draftScope;
        var caret = PromptBox.CaretIndex;
        var folders = await storage.OpenFolderPickerAsync(new() { Title = "Insert folder path" });
        if (scope != _draftScope || draft != PromptBox.Text || folders.Count == 0 || folders[0].TryGetLocalPath() is not { } path)
        {
            return;
        }

        PromptBox.CaretIndex = caret;
        PromptBox.SelectedText = path;
        _ = PromptBox.Focus();
    }

    /// <summary>Filters while editing and dismisses once the query ends.</summary>
    private void RefreshMentions()
    {
        var end = PromptBox.CaretIndex;
        if (PromptBox.Text is not { } text || end <= _mentionStart || end > text.Length || text[_mentionStart] != '@')
        {
            CloseMentions();
            return;
        }

        var query = text[(_mentionStart + 1)..end];
        var matches = _choices.FindAll(item => item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Aliases?.Exists(alias => alias.Contains(query, StringComparison.OrdinalIgnoreCase)) == true);
        if (matches.Count == 0 || query.AsSpan().ContainsAny(' ', '\n', '\t'))
        {
            CloseMentions();
            return;
        }

        MentionList.ItemsSource = matches;
        MentionList.SelectedIndex = 0;
        MentionPopup.IsOpen = true;
        MentionList.ScrollIntoView(0);
    }

    /// <summary>Routes navigation before the usual send shortcuts.</summary>
    /// <param name="args">Editor keystroke.</param>
    /// <returns>Whether the menu handled the command.</returns>
    private bool HandleMentionKey(KeyEventArgs args)
    {
        if (!MentionPopup.IsOpen)
        {
            return false;
        }

        if ((args.KeyModifiers & ~KeyModifiers.Shift) != 0 || args is { KeyModifiers: KeyModifiers.Shift, Key: Key.Enter or Key.Tab })
        {
            CloseMentions();
            return false;
        }

        switch (args.Key)
        {
            case Key.Up or Key.Down:
            {
                var count = MentionList.ItemCount;
                MentionList.SelectedIndex = (MentionList.SelectedIndex + count + (args.Key == Key.Up ? -1 : 1)) % count;
                MentionList.ScrollIntoView(MentionList.SelectedIndex);
                break;
            }

            case Key.Enter or Key.Tab:
            {
                AcceptMention(MentionList.SelectedItem as PromptChoice);
                break;
            }

            case Key.Escape:
            {
                CloseMentions();
                break;
            }

            default:
            {
                if (IsNavigation(args.Key))
                {
                    CloseMentions();
                }

                return false;
            }
        }

        args.Handled = true;
        return true;
    }

    /// <summary>Chooses only the tapped row, never the scrollbar or background.</summary>
    /// <param name="sender">Suggestion list.</param>
    /// <param name="args">Tap event.</param>
    private void OnMentionTapped(object? sender, TappedEventArgs args)
    {
        if (args.Source is Control { DataContext: PromptChoice item })
        {
            AcceptMention(item);
        }
    }

    /// <summary>Replaces only the active search token, including when editing mid-sentence.</summary>
    /// <param name="choice">Selected action.</param>
    private void AcceptMention(PromptChoice? choice)
    {
        var start = _mentionStart;
        var end = PromptBox.CaretIndex;
        CloseMentions();
        if (choice is null || start < 0 || start >= end || PromptBox.Text is not { } text || end > text.Length || text[start] != '@')
        {
            return;
        }

        PromptBox.SelectionStart = start;
        PromptBox.SelectionEnd = end;
        PromptBox.SelectedText = string.Empty;
        PromptBox.CaretIndex = start;
        choice.Apply();
    }

    /// <summary>Discards the transient suggestions while leaving the source untouched.</summary>
    private void CloseMentions()
    {
        _mentionStart = -1;
        MentionPopup.IsOpen = false;
        MentionList.ItemsSource = null;
        _choices.Clear();
    }
}
