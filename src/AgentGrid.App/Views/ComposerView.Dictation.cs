// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using AgentGrid.App.Services.Dictation;
using AgentGrid.App.ViewModels;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace AgentGrid.App.Views;

/// <summary>Controls a single local dictation session for the visible draft.</summary>
internal sealed partial class ComposerView
{
    /// <summary>The action offered after a recoverable dictation failure.</summary>
    private const string RetryVoice = "Try again";

    /// <summary>Stops capture and keeps the speech recorded so far.</summary>
    private CancellationTokenSource? _stopRecording;

    /// <summary>Discards the current recording or pending transcription.</summary>
    private CancellationTokenSource? _discardRecording;

    /// <summary>Prevents a held shortcut from accepting the privacy prompt.</summary>
    private bool _shortcutDown;

    /// <summary>Gets or sets the local speech provider.</summary>
    internal Func<Action, Action, CancellationToken, CancellationToken, Task<string>> Recognize { get; set; } = LocalDictation.RunAsync;

    /// <summary>Gets a value indicating whether capture or transcription is still in progress.</summary>
    internal bool IsDictating => _discardRecording is not null;

    /// <summary>Closes the voice controls and discards any pending result.</summary>
    internal void DismissVoice()
    {
        if (!VoicePanel.IsVisible)
        {
            return;
        }

        _discardRecording?.Cancel();
        VoicePanel.IsVisible = false;
        if (IsEffectivelyVisible)
        {
            _ = PromptBox.Focus();
        }
    }

    /// <summary>Keeps dictated words apart from adjacent text at the insertion point.</summary>
    /// <param name="draft">Existing text.</param>
    /// <param name="caret">Insertion point.</param>
    /// <param name="speech">Recognized phrase.</param>
    /// <returns>The phrase with any necessary spaces.</returns>
    private static string SeparateWords(string draft, int caret, string speech)
    {
        if (caret > 0 && char.IsLetterOrDigit(draft[caret - 1]) && char.IsLetterOrDigit(speech[0]))
        {
            speech = $" {speech}";
        }

        return caret < draft.Length && char.IsLetterOrDigit(draft[caret]) && !char.IsWhiteSpace(speech[^1]) ? $"{speech} " : speech;
    }

    /// <summary>Connects voice actions to the composer without accessing the microphone.</summary>
    private void InitializeDictation()
    {
        Dictate.Click += (_, _) => ToggleVoice();
        VoiceAction.Click += (_, _) => ToggleVoice();
        VoiceCancel.Click += (_, _) => DismissVoice();
        AddHandler(KeyDownEvent, OnVoiceKey, RoutingStrategies.Tunnel);
        AddHandler(
            KeyUpEvent,
            (_, args) =>
            {
                if (args.Key == Key.D)
                {
                    _shortcutDown = false;
                }
            },
            RoutingStrategies.Tunnel);
        LostFocus += (_, _) =>
        {
            if (!IsKeyboardFocusWithin)
            {
                _shortcutDown = false;
            }
        };
        DataContextChanged += (_, _) => DismissVoice();
        DetachedFromVisualTree += (_, _) => DismissVoice();
    }

    /// <summary>Handles the shortcut while focus is inside the composer.</summary>
    /// <param name="sender">The composer.</param>
    /// <param name="args">The pressed key.</param>
    private void OnVoiceKey(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Escape && VoicePanel.IsVisible)
        {
            args.Handled = true;
            DismissVoice();
        }
        else if (args.Key == Key.D && args.KeyModifiers is (KeyModifiers.Control | KeyModifiers.Shift) or (KeyModifiers.Meta | KeyModifiers.Shift))
        {
            args.Handled = true;
            if (!_shortcutDown)
            {
                _shortcutDown = true;
                ToggleVoice();
            }
        }
    }

    /// <summary>Shows the privacy notice before starting capture, or finishes an active recording.</summary>
    private void ToggleVoice()
    {
        if (IsDictating)
        {
            if (_stopRecording is { IsCancellationRequested: false } stop && VoiceAction.IsEnabled)
            {
                VoiceAction.IsEnabled = false;
                VoiceStatus.Text = "Stopping microphone…";
                stop.Cancel();
            }

            return;
        }

        if (!VoicePanel.IsVisible)
        {
            ShowVoice("FFmpeg records up to two minutes. Whisper turns speech into text on this computer. Audio stays in memory. Review the text before sending.", "Start recording");
            return;
        }

        _ = RecordAsync();
    }

    /// <summary>Presents a prompt or a recoverable error.</summary>
    /// <param name="message">What will happen or went wrong.</param>
    /// <param name="action">The next step.</param>
    private void ShowVoice(string message, string action)
    {
        VoiceStatus.Text = message;
        RecordingDot.IsVisible = false;
        VoicePanel.IsVisible = true;
        ButtonPresentation.Set(VoiceAction, action, action == RetryVoice ? "Glyph-reload" : "Glyph-record");
        VoiceAction.IsEnabled = true;
        VoiceHelp.IsVisible = true;
        _ = VoiceAction.Focus();
    }

    /// <summary>Records a single phrase, preserving the original draft on failure.</summary>
    /// <returns>The operation through transcription and insertion.</returns>
    private async Task RecordAsync()
    {
        using var cancel = new CancellationTokenSource();
        using var stop = new CancellationTokenSource();
        _discardRecording = cancel;
        _stopRecording = stop;
        var draft = PromptBox.Text ?? string.Empty;
        var caret = PromptBox.CaretIndex;
        var main = DataContext as MainViewModel;
        var thread = main?.Selected;
        VoiceStatus.Text = "Waiting for microphone access…";
        RecordingDot.IsVisible = false;
        VoiceHelp.IsVisible = false;
        ButtonPresentation.Set(VoiceAction, "Stop recording", "Glyph-stop-circle");
        VoiceAction.IsEnabled = false;
        _ = VoiceCancel.Focus();
        var token = cancel.Token;
        try
        {
            var speech = await Task.Run(() => Recognize(() => Dispatcher.UIThread.Post(Recording), () => Dispatcher.UIThread.Post(Processing), stop.Token, token), token);
            token.ThrowIfCancellationRequested();
            InsertSpeech(draft, caret, speech, main?.Selected == thread);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The user closed the voice controls.
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException or Win32Exception)
        {
            if (!token.IsCancellationRequested)
            {
                ShowVoice(error is InvalidOperationException ? error.Message : "Could not run the local speech tools. Check file access and microphone permissions.", RetryVoice);
            }
        }
        finally
        {
            _discardRecording = null;
            _stopRecording = null;
        }

        void Recording() => UpdateVoice(cancel, recording: true);

        void Processing() => UpdateVoice(cancel, recording: false);
    }

    /// <summary>Inserts the words only in the draft where recording started.</summary>
    /// <param name="draft">Original text.</param>
    /// <param name="caret">Original insertion point.</param>
    /// <param name="speech">The transcript.</param>
    /// <param name="sameTask">Whether the same task is still selected.</param>
    private void InsertSpeech(string draft, int caret, string speech, bool sameTask)
    {
        if (!sameTask || !PromptBox.Text.AsSpan().SequenceEqual(draft))
        {
            ShowVoice("The draft changed. Dictation was discarded to keep your edits.", RetryVoice);
            return;
        }

        VoicePanel.IsVisible = false;
        _ = PromptBox.Focus();
        speech = SeparateWords(draft, caret, speech);
        PromptBox.SelectionStart = caret;
        PromptBox.SelectionEnd = caret;
        PromptBox.SelectedText = speech;
        PromptBox.CaretIndex = caret + speech.Length;
    }

    /// <summary>Reports capture progress only for the current session.</summary>
    /// <param name="session">The operation reporting progress.</param>
    /// <param name="recording">Whether the microphone is active.</param>
    private void UpdateVoice(CancellationTokenSource session, bool recording)
    {
        if (_discardRecording != session || session.IsCancellationRequested)
        {
            return;
        }

        VoiceStatus.Text = recording ? "Recording… Speak now. Stop to insert the text, or press Esc to discard." : "Transcribing on this computer…";
        RecordingDot.IsVisible = recording;
        VoiceAction.IsEnabled = recording;
    }
}
