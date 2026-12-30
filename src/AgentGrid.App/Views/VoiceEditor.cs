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
        var caret = editor.SelectionStart == editor.SelectionEnd ? editor.CaretIndex : Math.Max(editor.SelectionStart, editor.SelectionEnd);
        var insertion = new VoiceInsertion(original ?? string.Empty, caret, editor.MaxLength);
        using var voice = new VoiceViewModel(heading, main is not null, insertion);
        var result = await new VoiceWindow(voice).ShowDialog<string?>(owner);
        if (result is null || editor.DataContext != context || editor.Text != original || Context(main) != target
            || !ReferenceEquals(TopLevel.GetTopLevel(editor), owner))
        {
            return;
        }

        Apply(editor, main, voice, result, caret);
        _ = editor.Focus();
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
    /// <param name="caret">Captured insertion point before opening the dialog.</param>
    private static void Apply(TextBox editor, MainViewModel? main, VoiceViewModel voice, string result, int caret)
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
            var insertion = new VoiceInsertion(editor.Text ?? string.Empty, caret, editor.MaxLength);
            if (insertion.Fits(voice.Transcript))
            {
                editor.SelectionStart = caret;
                editor.SelectionEnd = caret;
                editor.SelectedText = insertion.Format(voice.Transcript);
            }
        }
    }
}
