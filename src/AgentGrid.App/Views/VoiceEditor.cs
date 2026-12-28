// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Applies a reviewed result to the unchanged editor that invoked dictation.</summary>
internal static class VoiceEditor
{
    /// <summary>Stages voice input and checks that the target still owns this draft.</summary>
    /// <param name="editor">Destination field.</param>
    /// <param name="heading">Purpose shown in the dialog.</param>
    /// <param name="main">Optional composer accepting attachments.</param>
    /// <returns>Dialog completion.</returns>
    internal static async Task OpenAsync(TextBox editor, string heading, MainViewModel? main = null)
    {
        if (TopLevel.GetTopLevel(editor) is not Window owner)
        {
            return;
        }

        var context = editor.DataContext;
        var original = editor.Text;
        var target = Context(main);
        using var voice = new VoiceViewModel(heading, main is not null, Remaining(editor));
        var result = await new VoiceWindow(voice).ShowDialog<string?>(owner);
        if (result is null || editor.DataContext != context || editor.Text != original || Context(main) != target
            || !ReferenceEquals(TopLevel.GetTopLevel(editor), owner))
        {
            return;
        }

        Apply(editor, main, voice, result);
        _ = editor.Focus();
    }

    /// <summary>Appends without replacing an existing selection or truncating a bounded note.</summary>
    /// <param name="editor">Destination field.</param>
    /// <param name="speech">Accepted text.</param>
    internal static void Insert(TextBox editor, string speech)
    {
        var original = editor.Text ?? string.Empty;
        var text = original.Length == 0 || char.IsWhiteSpace(original[^1]) ? original + speech : $"{original} {speech}";
        if (editor.MaxLength > 0 && text.Length > editor.MaxLength)
        {
            return;
        }

        editor.Text = text;
        editor.CaretIndex = text.Length;
    }

    /// <summary>Reserves space for the existing draft and a word separator.</summary>
    /// <param name="editor">Destination field.</param>
    /// <returns>Available characters.</returns>
    private static int Remaining(TextBox editor)
    {
        var existing = editor.Text ?? string.Empty;
        var space = existing.Length > 0 && !char.IsWhiteSpace(existing[^1]) ? 1 : 0;
        return editor.MaxLength == 0 ? int.MaxValue : Math.Max(0, editor.MaxLength - existing.Length - space);
    }

    /// <summary>Identifies the active composer context.</summary>
    /// <param name="main">The calling Master.</param>
    /// <returns>Current project and conversation.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static (ThreadViewModel? Thread, ProjectViewModel? Project) Context(MainViewModel? main) => (main?.Selected, main?.Projects.Selected);

    /// <summary>Commits only the selected result.</summary>
    /// <param name="editor">Destination field.</param>
    /// <param name="main">Attachment target.</param>
    /// <param name="voice">Reviewed audio.</param>
    /// <param name="result">Approved action.</param>
    private static void Apply(TextBox editor, MainViewModel? main, VoiceViewModel voice, string result)
    {
        if (result == "attach" && main is not null && voice.Clip is { } clip)
        {
            try
            {
                main.Composer.AttachVoice(clip.Path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                main.Error = "Could not attach this recording. Check available storage and folder permissions.";
            }
        }
        else if (result == "text")
        {
            Insert(editor, voice.Transcript);
        }
    }
}
