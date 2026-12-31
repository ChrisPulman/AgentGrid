// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using AgentGrid.App.Services.Dictation;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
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

    /// <summary>The window from which this recording started.</summary>
    private Window? _voiceSource;

    /// <summary>Gets the non-activating recording or setup notice.</summary>
    internal DictationIndicator? Indicator { get; private set; }

    /// <summary>Gets or sets the local speech provider.</summary>
    internal Func<Action, Action, CancellationToken, CancellationToken, Task<string>> Recognize { get; set; } = LocalDictation.RunAsync;

    /// <summary>Gets a value indicating whether capture or transcription is still in progress.</summary>
    internal bool IsDictating => _discardRecording is not null;

    /// <summary>Gets a value indicating whether the notice, capture or retry controls are open.</summary>
    internal bool HasVoicePanel => IsDictating || VoicePanel.IsVisible || Indicator is not null;

    /// <summary>Closes the voice controls and discards any pending result.</summary>
    internal void DismissVoice()
    {
        var restoreFocus = VoicePanel.IsKeyboardFocusWithin;
        _discardRecording?.Cancel();
        CloseIndicator();
        VoicePanel.IsVisible = false;
        if (restoreFocus && IsEffectivelyVisible)
        {
            _ = PromptBox.Focus();
        }
    }

    /// <summary>Starts from a single press, or stops the current recording.</summary>
    /// <param name="source">Window receiving the command.</param>
    internal void ToggleVoice(Window source)
    {
        if (IsDictating)
        {
            StopVoice();
            return;
        }

        CloseIndicator();
        _voiceSource = source;
        _ = RecordAsync();
    }

    /// <summary>Connects voice actions without accessing the microphone.</summary>
    private void InitializeDictation()
    {
        Dictate.Click += (_, _) => StartOrStop();
        VoiceAction.Click += (_, _) => StartOrStop();
        VoiceCancel.Click += (_, _) => DismissVoice();
        DataContextChanged += (_, _) => DismissVoice();
        DetachedFromVisualTree += (_, _) => DismissVoice();

        void StartOrStop()
        {
            if (TopLevel.GetTopLevel(this) is Window window)
            {
                ToggleVoice(window);
            }
        }
    }

    /// <summary>Stops capture without discarding samples or starting another transcription.</summary>
    private void StopVoice()
    {
        if (_stopRecording is not { IsCancellationRequested: false } stop || VoicePanel.IsVisible)
        {
            return;
        }

        CloseIndicator();
        VoiceStatus.Text = "Stopping microphone…";
        stop.Cancel();
    }

    /// <summary>Displays instructions or an error without taking focus.</summary>
    /// <param name="message">Recovery instructions.</param>
    /// <param name="setup">Whether the recognizer needs setup.</param>
    private void ShowVoice(string message, bool setup = false)
    {
        VoiceStatus.Text = message;
        VoiceAction.IsVisible = !setup;
        VoiceAction.IsEnabled = !setup;
        VoiceHelp.IsVisible = true;
        ButtonPresentation.Set(VoiceAction, RetryVoice, "Glyph-reload");
        VoicePanel.IsVisible = !setup && IsEffectivelyVisible && ReferenceEquals(_voiceSource, TopLevel.GetTopLevel(this));
        if (VoicePanel.IsVisible)
        {
            CloseIndicator();
            return;
        }

        PresentIndicator(message, setup ? DictationPhase.Setup : DictationPhase.Error);
    }

    /// <summary>Shows one compact status window on the initiating screen.</summary>
    /// <param name="message">Status or setup instructions.</param>
    /// <param name="phase">The active stage of dictation.</param>
    private void PresentIndicator(string message, DictationPhase phase)
    {
        if ((_voiceSource is { IsVisible: true } ? _voiceSource : TopLevel.GetTopLevel(this) as Window) is not { } active)
        {
            return;
        }

        if (Indicator is { } existing)
        {
            existing.Present(active, message, phase);
            return;
        }

        var notice = new DictationIndicator();
        Indicator = notice;
        notice.CancelRequested += (_, _) => DismissVoice();
        notice.StopRequested += (_, _) => StopVoice();
        notice.Closed += (_, _) =>
        {
            if (ReferenceEquals(Indicator, notice))
            {
                Indicator = null;
                DismissVoice();
            }
        };
        notice.Present(active, message, phase);
    }

    /// <summary>Closes a notice without treating a normal stop as a cancellation.</summary>
    private void CloseIndicator()
    {
        var notice = Indicator;
        Indicator = null;
        notice?.Close();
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
        VoiceStatus.Text = "Checking local speech recognition…";
        VoicePanel.IsVisible = false;
        VoiceAction.IsVisible = false;
        VoiceHelp.IsVisible = false;
        var token = cancel.Token;
        try
        {
            PresentIndicator("Checking local dictation…", DictationPhase.Checking);
            var speech = await Task.Run(() => Recognize(() => Dispatcher.UIThread.Post(Recording), () => Dispatcher.UIThread.Post(Processing), stop.Token, token), token);
            token.ThrowIfCancellationRequested();
            InsertSpeech(draft, caret, speech, main?.Selected == thread);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The user closed the voice controls.
        }
        catch (DictationSetupException error)
        {
            if (!token.IsCancellationRequested)
            {
                ShowVoice(error.Message, setup: true);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException or Win32Exception)
        {
            if (!token.IsCancellationRequested)
            {
                ShowVoice(error is InvalidOperationException ? error.Message : "Could not run the local speech tools. Check file access and microphone permissions.");
            }
        }
        finally
        {
            _discardRecording = null;
            _stopRecording = null;
            _voiceSource = null;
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
            ShowVoice("The draft changed. Dictation was discarded to keep your edits.");
            return;
        }

        CloseIndicator();
        VoicePanel.IsVisible = false;
        speech = new VoiceInsertion(draft, caret, PromptBox.MaxLength).Format(speech);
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

        if (recording)
        {
            if (_stopRecording is { IsCancellationRequested: false })
            {
                VoiceStatus.Text = "Recording…";
                PresentIndicator(OperatingSystem.IsMacOS() ? "Recording · ⌘⇧D" : "Recording · Ctrl+Shift+D", DictationPhase.Recording);
            }

            return;
        }

        CloseIndicator();
        VoiceStatus.Text = "Transcribing on this computer…";
        VoicePanel.IsVisible = true;
    }
}
