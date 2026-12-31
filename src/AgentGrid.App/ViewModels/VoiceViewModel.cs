// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Dictation;

namespace AgentGrid.App.ViewModels;

/// <summary>Owns one recording and its revocable transcription review.</summary>
/// <param name="heading">Target editor.</param>
/// <param name="attachments">Whether the target accepts files.</param>
/// <param name="insertion">Spacing and length constraints at the original insertion point.</param>
internal sealed class VoiceViewModel(string heading, bool attachments, VoiceInsertion insertion = default) : ViewModel, IDisposable
{
    /// <summary>Current operation cancellation.</summary>
    private Action? _running;

    /// <summary>Ends capture without discarding the recording.</summary>
    private CancellationTokenSource? _stop;

    /// <summary>Interrupts playback independently of closing the editor.</summary>
    private CancellationTokenSource? _playback;

    /// <summary>Discards late results after dismissal.</summary>
    private bool _closed;

    /// <summary>Gets the editor destination.</summary>
    public string Heading => heading;

    /// <summary>Gets the last safe progress message.</summary>
    public string Status { get; internal set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the audio summary.</summary>
    public string ClipDescription => Clip?.Description ?? "No recording selected";

    /// <summary>Gets or sets the editable transcript.</summary>
    public string Transcript
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(CanCleanUp));
            Raise(nameof(CanAccept));
            Raise(nameof(LimitMessage));
        }
    } = string.Empty;

    /// <summary>Gets or sets the remote URL.</summary>
    public string Endpoint { get; set => Edit(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the speech model.</summary>
    public string Model { get; set => Edit(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the optional variable name.</summary>
    public string TokenVariable { get; set => Edit(ref field, value); } = string.Empty;

    /// <summary>Gets or sets a value indicating whether transcription uses a remote endpoint.</summary>
    public bool Remote { get; set => Edit(ref field, value); }

    /// <summary>Gets a value indicating whether an operation is pending.</summary>
    public bool Busy => _running is not null;

    /// <summary>Gets a value indicating whether capture is active.</summary>
    public bool Recording => _stop is not null;

    /// <summary>Gets whether the clip is playing.</summary>
    public bool Playing => _playback is not null;

    /// <summary>Gets the current action for sighted and screen reader users.</summary>
    public string PlaybackAction => Playing ? "Stop playback" : "Play clip";

    /// <summary>Gets whether playback can be started or stopped.</summary>
    public bool CanTogglePlayback => HasClip && (!Busy || _playback is { IsCancellationRequested: false });

    /// <summary>Gets a value indicating whether audio is available.</summary>
    public bool HasClip => Clip is not null;

    /// <summary>Gets a value indicating whether this destination supports files.</summary>
    public bool SupportsAttachments => attachments;

    /// <summary>Gets a value indicating whether audio can be attached.</summary>
    public bool CanAttach => attachments && HasClip && !Busy;

    /// <summary>Gets whether the draft can be shortened, even when it is too long to insert.</summary>
    public bool CanCleanUp => !Busy && !string.IsNullOrWhiteSpace(Transcript);

    /// <summary>Gets a value indicating whether text can be inserted.</summary>
    public bool CanAccept => CanCleanUp && insertion.Fits(Transcript);

    /// <summary>Gets an explanation when inserting would exceed the original editor limit.</summary>
    public string LimitMessage => insertion.Fits(Transcript) ? string.Empty : $"Shorten the transcript to {insertion.Limit(Transcript)} characters to fit the current draft.";

    /// <summary>Gets a value indicating whether recording can be stopped.</summary>
    public bool CanStop => _stop is { IsCancellationRequested: false };

    /// <summary>Gets a value indicating whether a remote review is pending.</summary>
    public bool HasReview => Review.Length > 0 && !Busy;

    /// <summary>Gets the exact approved audio and destination description.</summary>
    public string Review { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the recording owned by this editor.</summary>
    internal VoiceClip? Clip { get; private set; }

    /// <inheritdoc/>
    public void Dispose()
    {
        Cancel();
        if (!Busy)
        {
            Release();
        }
    }

    /// <summary>Discards work when closing the editor.</summary>
    internal void Cancel()
    {
        _closed = true;
        _running?.Invoke();
    }

    /// <summary>Stops capture while retaining the audio.</summary>
    internal void Stop()
    {
        _stop?.Cancel();
        Raise(nameof(CanStop));
    }

    /// <summary>Removes the clip and its upload approval, keeping the editable draft.</summary>
    internal void Discard()
    {
        if (Busy)
        {
            _running?.Invoke();
            return;
        }

        ReleaseClip();
        Status = CanCleanUp ? "Clip discarded. Your transcript is still available." : "Recording discarded.";
        Refresh();
    }

    /// <summary>Trims each line without sending text anywhere.</summary>
    internal void Cleanup()
    {
        if (CanCleanUp)
        {
            Transcript = string.Join(Environment.NewLine, Transcript.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        }
    }

    /// <summary>Starts recording only from an explicit user action.</summary>
    /// <returns>Capture completion.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RecordAsync() => RunAsync(async token =>
    {
        using var stop = new CancellationTokenSource();
        _stop = stop;
        Status = "Opening the microphone…";
        Refresh();
        void Started()
        {
            if (_stop == stop)
            {
                Status = "Recording… Stop to review the audio.";
            }
        }

        var audio = await Microphone.RecordAsync(() => Avalonia.Threading.Dispatcher.UIThread.Post(Started), stop.Token, token);
        token.ThrowIfCancellationRequested();
        if (audio.Length == 0)
        {
            Status = "Recording stopped before any audio arrived.";
            return;
        }

        Replace(new(audio));
    });

    /// <summary>Imports an independent recording copy.</summary>
    /// <param name="path">User-selected WAV.</param>
    /// <returns>Import completion.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LoadAsync(string path) => RunAsync(async token => Replace(await VoiceClip.FromFileAsync(path, token)));

    /// <summary>Stops playback without closing the review, or plays the current clip.</summary>
    /// <returns>Completion of the requested action.</returns>
    internal Task PlayAsync()
    {
        if (_playback is { } current)
        {
            var stopping = current.CancelAsync();
            Raise(nameof(CanTogglePlayback));
            return stopping;
        }

        return Busy || _closed || Clip is not { } clip ? Task.CompletedTask : RunAsync(async token =>
        {
            using var playback = CancellationTokenSource.CreateLinkedTokenSource(token);
            _playback = playback;
            Status = "Playing on this computer…";
            Refresh();
            try
            {
                await NativeAudio.PlayAsync(clip.Audio, playback.Token);
                playback.Token.ThrowIfCancellationRequested();
                Status = "Playback complete.";
            }
            catch (OperationCanceledException) when (playback.IsCancellationRequested && !token.IsCancellationRequested)
            {
                Status = "Playback stopped.";
            }
            finally
            {
                _playback = null;
            }
        });
    }

    /// <summary>Transcribes locally or stages a disclosure without uploading.</summary>
    /// <returns>Review or transcription completion.</returns>
    internal Task PrepareAsync()
    {
        if (Busy || Clip is not { } clip)
        {
            return Task.CompletedTask;
        }

        if (!Remote)
        {
            return RunAsync(async token =>
            {
                Status = "Transcribing on this computer…";
                var (program, model) = LocalDictation.ResolveModel();
                AppendTranscript(await LocalDictation.TranscribeAsync(program, model, clip.Audio, token));
                Status = "Review the transcript before inserting it.";
            });
        }

        Status = RemoteSpeech.Validate(Endpoint, Model, TokenVariable);
        Review = Status.Length == 0 ? $"Upload the entire WAV ({ClipDescription}) to {Endpoint} using {Model}. The provider may retain audio or charge for transcription." : string.Empty;
        Raise(nameof(HasReview));
        return Task.CompletedTask;
    }

    /// <summary>Consumes one explicit approval for the disclosed upload.</summary>
    /// <returns>Upload completion.</returns>
    internal Task SendAsync()
    {
        if (!HasReview || Clip is not { } clip)
        {
            return Task.CompletedTask;
        }

        Review = string.Empty;
        return RunAsync(async token =>
        {
            Status = "Transcribing with the selected provider…";
            AppendTranscript(await RemoteSpeech.SendAsync(Endpoint, Model, TokenVariable, clip.Audio, token));
            Status = "Review the transcript before inserting it.";
        });
    }

    /// <summary>Keeps prior edits when transcribing another clip.</summary>
    /// <param name="speech">New text returned by the selected recognizer.</param>
    private void AppendTranscript(string speech)
    {
        if (!string.IsNullOrWhiteSpace(speech))
        {
            Transcript = string.IsNullOrWhiteSpace(Transcript) ? speech : string.Concat(Transcript, Environment.NewLine, speech);
        }
    }

    /// <summary>Revokes any review whenever the destination changes.</summary>
    /// <typeparam name="T">Field type.</typeparam>
    /// <param name="storage">Backing field.</param>
    /// <param name="value">New value.</param>
    /// <param name="name">Property name.</param>
    private void Edit<T>(ref T storage, T value, [CallerMemberName] string name = "")
    {
        if (Busy || !Set(ref storage, value, name))
        {
            return;
        }

        Review = string.Empty;
        Raise(nameof(HasReview));
    }

    /// <summary>Serializes access and releases dismissed recordings after pending I/O stops.</summary>
    /// <param name="operation">Operation on the owned recording.</param>
    /// <returns>Operation completion.</returns>
    private async Task RunAsync(Func<CancellationToken, Task> operation)
    {
        if (Busy || _closed)
        {
            return;
        }

        using var cancel = new CancellationTokenSource();
        _running = cancel.Cancel;
        Refresh();
        try
        {
            await operation(cancel.Token);
        }
        catch (OperationCanceledException)
        {
            Status = "Cancelled.";
        }
        catch (InvalidOperationException error)
        {
            Status = error.Message;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException or InvalidDataException)
        {
            Status = "Could not process the audio. Check microphone access, tools and WAV format.";
        }
        finally
        {
            _running = null;
            _stop = null;
            if (_closed || cancel.IsCancellationRequested)
            {
                Release();
            }

            Refresh();
        }
    }

    /// <summary>Publishes only successfully acquired audio.</summary>
    /// <param name="clip">Owned local copy.</param>
    private void Replace(VoiceClip clip)
    {
        ReleaseClip();
        Clip = clip;
        Status = "Listen to the recording before sharing it.";
    }

    /// <summary>Removes temporary data from this session.</summary>
    private void Release()
    {
        ReleaseClip();
        Transcript = string.Empty;
    }

    /// <summary>Revokes approval and releases only the temporary audio.</summary>
    private void ReleaseClip()
    {
        Clip?.Dispose();
        Clip = null;
        Review = string.Empty;
    }

    /// <summary>Reports all derived command states.</summary>
    private void Refresh()
    {
        Raise(nameof(Busy));
        Raise(nameof(Recording));
        Raise(nameof(Playing));
        Raise(nameof(PlaybackAction));
        Raise(nameof(CanTogglePlayback));
        Raise(nameof(CanStop));
        Raise(nameof(HasClip));
        Raise(nameof(ClipDescription));
        Raise(nameof(CanCleanUp));
        Raise(nameof(CanAccept));
        Raise(nameof(CanAttach));
        Raise(nameof(HasReview));
    }
}
