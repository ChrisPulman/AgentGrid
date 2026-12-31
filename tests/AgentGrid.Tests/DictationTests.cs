// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Dictation;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using ReactiveUI.Primitives.Concurrency;
using SDL3;

namespace AgentGrid.Tests;

/// <summary>Exercises dictation with explicit opt-in for physical capture.</summary>
[NotInParallel]
internal sealed class DictationTests
{
    /// <summary>Voice status panel.</summary>
    private const string PanelName = "VoicePanel";

    /// <summary>Control outside the prompt.</summary>
    private const string OutsideName = "SetUpLeader";

    /// <summary>The composer in the main window.</summary>
    private const string ComposerName = "Composer";

    /// <summary>The live status in the composer.</summary>
    private const string VoiceStatusName = "VoiceStatus";

    /// <summary>The prompt editor.</summary>
    private const string PromptName = "PromptBox";

    /// <summary>The microphone button and its accessible name.</summary>
    private const string MicrophoneName = "Dictate";

    /// <summary>The text on either side of the caret.</summary>
    private const string Draft = "Review tests";

    /// <summary>Prefix shown after the first samples arrive.</summary>
    private const string RecordingStatus = "Recording";

    /// <summary>Checks native input and Escape without ever forwarding microphone samples to a recognizer.</summary>
    /// <returns>The isolated Master session.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task NativeCaptureCancellation() => HeadlessApp.RunAsync(static async () =>
    {
        if (Environment.GetEnvironmentVariable("SDL_AUDIO_DRIVER") == "dummy")
        {
            // Check the active backend before the shortcut can open an input device.
            NativeAudio.Initialize();
            await Assert.That(SDL.GetCurrentAudioDriver()).IsEqualTo("dummy");
        }
        else if (Environment.GetEnvironmentVariable("AGENTGRID_TEST_MICROPHONE") != "1")
        {
            Skip.Test("Use SDL_AUDIO_DRIVER=dummy or opt in to physical capture with AGENTGRID_TEST_MICROPHONE=1.");
            return;
        }

        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        var view = window.FindControl<ComposerView>(ComposerName)!;
        try
        {
            var editor = view.FindControl<TextBox>(PromptName)!;
            var status = view.FindControl<TextBlock>(VoiceStatusName)!;
            view.Recognize = CaptureOnlyAsync;
            _ = editor.Focus();
            window.KeyTextInput(Draft);
            Shortcut(window);
            await Assert.That(view.IsDictating).IsTrue();

            // Keep the status read on the owning dispatcher, including after the first await.
            const int pollMilliseconds = 20;
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(pollMilliseconds));
            while (view.IsDictating && status.Text?.StartsWith(RecordingStatus, StringComparison.Ordinal) != true)
            {
                _ = await timer.WaitForNextTickAsync();
            }

            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            await Wait.UntilAsync(() => !view.IsDictating);
            await Assert.That(status.Text).StartsWith(RecordingStatus);
            await Assert.That(view.FindControl<StackPanel>(PanelName)!.IsVisible).IsFalse();
            await Assert.That(editor.IsFocused).IsTrue();
            await Assert.That(main.Composer.Prompt).IsEqualTo(Draft);
            await Assert.That(main.Selected).IsNull();
        }
        finally
        {
            view.DismissVoice();
            window.Close();
        }
    });

    /// <summary>Cancels a pending recognizer check without changing focus or the draft.</summary>
    /// <returns>The cancelled setup operation.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CancelStartup() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        var view = window.FindControl<ComposerView>(ComposerName)!;
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        view.Recognize = (_, _, _, cancel) => pending.Task.WaitAsync(cancel);
        try
        {
            main.Composer.Prompt = Draft;
            var outside = window.FindControl<Button>(OutsideName)!;
            await Assert.That(outside.Focus()).IsTrue();
            Shortcut(window);
            await Assert.That(view.Indicator!.IsVisible).IsTrue();
            await Assert.That(outside.IsFocused).IsTrue();
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            await Wait.UntilAsync(() => !view.IsDictating);
            await Assert.That(view.Indicator).IsNull();
            await Assert.That(main.Composer.Prompt).IsEqualTo(Draft);
            await Assert.That(outside.IsFocused).IsTrue();
        }
        finally
        {
            view.DismissVoice();
            window.Close();
        }
    });

    /// <summary>Exercises the local Whisper process using an explicitly supplied, nonprivate test phrase.</summary>
    /// <returns>The local transcription check.</returns>
    [Test]
    internal async Task LocalSpeechSample()
    {
        if (Environment.GetEnvironmentVariable("AGENTGRID_TEST_SPEECH_WAV") is not { Length: > 0 } path)
        {
            Skip.Test("Set AGENTGRID_TEST_SPEECH_WAV to a synthetic WAV saying 'Please review the changes and run the tests'.");
            return;
        }

        const string edited = "Earlier feedback";
        using var session = new VoiceViewModel("Note", false) { Transcript = edited };
        await session.LoadAsync(path);
        await session.PrepareAsync();
        var text = session.Transcript;
        await Assert.That(text).StartsWith(edited + Environment.NewLine);
        session.Discard();
        await Assert.That(session.Transcript).IsEqualTo(text);
        await Assert.That(text.Contains("review", StringComparison.OrdinalIgnoreCase)).IsTrue();
        await Assert.That(text.Contains("tests", StringComparison.OrdinalIgnoreCase)).IsTrue();
    }

    /// <summary>The shortcut starts capture in both themes and inserts an editable result.</summary>
    /// <param name="theme">The theme under test.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(ThemeChoice.Light)]
    [Arguments(ThemeChoice.Dark)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task InsertsAtCaret(ThemeChoice theme) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, theme);
        await using var main = new MainViewModel(new(folder.Path), new() { Theme = theme }, themes, null, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Assert.That(window.ActualThemeVariant).IsEqualTo(theme == ThemeChoice.Dark ? ThemeVariant.Dark : ThemeVariant.Light);
        var view = window.FindControl<ComposerView>(ComposerName)!;
        var box = view.FindControl<TextBox>(PromptName)!;
        var mic = view.FindControl<Button>(MicrophoneName)!;
        var status = view.FindControl<TextBlock>(VoiceStatusName)!;
        await Assert.That(AutomationProperties.GetName(mic)).IsEqualTo(MicrophoneName);
        await Assert.That(AutomationProperties.GetHelpText(mic)).Contains("on this computer");
        await Assert.That(AutomationProperties.GetHelpText(mic)).Contains("Ctrl+Shift+D");
        view.Recognize = SpeakAsync;
        _ = box.Focus();
        window.KeyTextInput(Draft);
        box.CaretIndex = Draft.IndexOf(' ') + 1;
        Shortcut(window);
        await WaitForStatusAsync(status, RecordingStatus);
        await Assert.That(view.Indicator).IsNotNull();
        await Assert.That(view.Indicator!.IsVisible).IsTrue();
        await Pictures.SaveAsync(window, $"dictate-recording-{theme}");
        Shortcut(window);
        await Wait.UntilAsync(() => main.Composer.Prompt == "Review the tests");
        await Assert.That(view.Indicator).IsNull();
        await Assert.That(box.CaretIndex).IsEqualTo("Review the ".Length);
        await Assert.That(main.Selected).IsNull();
        window.KeyTextInput("unit ");
        await Assert.That(box.Text).IsEqualTo("Review the unit tests");
        window.Close();
    });

    /// <summary>Master and owned windows share one shortcut without moving keyboard focus.</summary>
    /// <param name="secondary">Whether the focused control is in an owned window.</param>
    /// <returns>The shortcut session.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ShortcutOutsideComposer(bool secondary) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        var view = window.FindControl<ComposerView>(ComposerName)!;
        var status = view.FindControl<TextBlock>(VoiceStatusName)!;
        var calls = 0;
        view.Recognize = (started, processing, stop, cancel) =>
        {
            _ = Interlocked.Increment(ref calls);
            return SpeakAsync(started, processing, stop, cancel);
        };
        var (source, outside) = InputSource(window, secondary);
        try
        {
            await Assert.That(outside.Focus()).IsTrue();
            const RawInputModifiers Modifiers = RawInputModifiers.Control | RawInputModifiers.Shift;
            source.KeyPress(Key.D, Modifiers, PhysicalKey.None, null);
            await WaitForStatusAsync(status, RecordingStatus);
            source.KeyPress(Key.D, Modifiers, PhysicalKey.None, null);
            source.KeyPress(Key.D, Modifiers, PhysicalKey.None, null);
            await Assert.That(view.IsDictating).IsTrue();
            await Assert.That(Volatile.Read(ref calls)).IsEqualTo(1);
            await Assert.That(outside.IsFocused).IsTrue();
            await Assert.That(view.Indicator!.IsVisible).IsTrue();
            source.KeyRelease(Key.D, Modifiers, PhysicalKey.None, null);
            Shortcut(source);
            await Wait.UntilAsync(() => !view.IsDictating);
            await Assert.That(main.Composer.Prompt).IsEqualTo("the");
            await Assert.That(outside.IsFocused).IsTrue();
            await Assert.That(view.Indicator).IsNull();
            Shortcut(source);
            await WaitForStatusAsync(status, RecordingStatus);
            source.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            source.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            await Wait.UntilAsync(() => !view.IsDictating);
            await Assert.That(main.Composer.Prompt).IsEqualTo("the");
            await Assert.That(outside.IsFocused).IsTrue();
            await Assert.That(view.Indicator).IsNull();
            await Assert.That(view.FindControl<StackPanel>(PanelName)!.IsVisible).IsFalse();
        }
        finally
        {
            view.DismissVoice();
            if (secondary)
            {
                source.Close();
            }

            window.Close();
        }
    });

    /// <summary>Settings can start a recording while the prompt is hidden and a different window can stop it.</summary>
    /// <returns>The preserved draft and status checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CrossWindowRecording() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        var view = window.FindControl<ComposerView>(ComposerName)!;
        view.Recognize = SpeakAsync;
        main.Settings.Open();
        await Wait.UntilAsync(() => !view.IsEffectivelyVisible);
        Shortcut(window);
        await WaitForStatusAsync(view.FindControl<TextBlock>(VoiceStatusName)!, RecordingStatus);
        var indicator = view.Indicator!;
        await Assert.That(indicator.ShowActivated).IsFalse();
        await Assert.That(indicator.Topmost).IsTrue();
        await Assert.That(indicator.FindControl<Button>("StopButton")!.IsVisible).IsTrue();
        var (other, input) = InputSource(window, secondary: true);
        _ = input.Focus();
        Shortcut(other);
        await Assert.That(indicator.IsVisible).IsFalse();
        await Wait.UntilAsync(() => !view.IsDictating);
        await Assert.That(main.Composer.Prompt).IsEqualTo("the");
        await Assert.That(input.IsFocused).IsTrue();
        await Assert.That(main.Settings.IsOpen).IsTrue();
        other.Close();
        window.Close();
    });

    /// <summary>A second microphone click can stop even before samples arrive.</summary>
    /// <returns>The delayed capture session.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task StopsWhileStarting() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        var view = window.FindControl<ComposerView>(ComposerName)!;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        view.Recognize = async (_, processing, stop, cancel) =>
        {
            entered.SetResult();
            var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var registration = stop.Register(stopped.SetResult);
            await stopped.Task.WaitAsync(cancel);
            processing();
            return "the";
        };
        try
        {
            var mic = view.FindControl<Button>(MicrophoneName)!;
            mic.RaiseEvent(new(Button.ClickEvent));
            await entered.Task.WaitAsync(Wait.Patience);
            await Assert.That(view.IsDictating).IsTrue();
            await Assert.That(view.Indicator).IsNotNull();
            var notice = view.Indicator!;
            await Assert.That(notice.StatusLabel.Text).Contains("Checking");
            await Assert.That(notice.StopButton.IsVisible).IsFalse();
            await Assert.That(notice.RecordingDot.IsVisible).IsFalse();
            await Assert.That(AutomationProperties.GetName(notice.CancelButton)).Contains("Cancel");
            await Pictures.SaveAsync(notice, "dictate-starting");
            mic.RaiseEvent(new(Button.ClickEvent));
            await Wait.UntilAsync(() => !view.IsDictating);
            await Assert.That(main.Composer.Prompt).IsEqualTo("the");
            await Assert.That(view.Indicator).IsNull();
        }
        finally
        {
            view.DismissVoice();
            window.Close();
        }
    });

    /// <summary>Missing setup explains the problem without an unusable retry action.</summary>
    /// <returns>The injected setup failure.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SetupFailure() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        var view = window.FindControl<ComposerView>(ComposerName)!;
        const string setupMessage = "Configure speech first";
        view.Recognize = static (_, _, _, _) => throw new DictationSetupException(setupMessage);
        var outside = window.FindControl<Button>(OutsideName)!;
        try
        {
            await Assert.That(view.PromptBox.Focus()).IsTrue();
            window.KeyTextInput(Draft);
            await Assert.That(outside.Focus()).IsTrue();
            Shortcut(window);
            await WaitForStatusAsync(view.FindControl<TextBlock>(VoiceStatusName)!, setupMessage);
            await Assert.That(view.FindControl<StackPanel>(PanelName)!.IsVisible).IsFalse();
            await Assert.That(view.FindControl<Button>("VoiceAction")!.IsVisible).IsFalse();
            await Assert.That(view.IsDictating).IsFalse();
            await Assert.That(view.Indicator).IsNotNull();
            await Assert.That(view.Indicator!.IsVisible).IsTrue();
            await Assert.That(view.Indicator.FindControl<HyperlinkButton>("SetupLink")!.IsVisible).IsTrue();
            await Assert.That(view.Indicator.FindControl<Button>("StopButton")!.IsVisible).IsFalse();
            await Assert.That(outside.IsFocused).IsTrue();
            window.KeyPress(Key.F1, RawInputModifiers.None, PhysicalKey.None, null);
            var link = view.Indicator.SetupLink;
            await Assert.That(link.IsFocused).IsTrue();
            await Assert.That(AutomationProperties.GetHelpText(link)).Contains(setupMessage);
            view.Indicator.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(view.Indicator).IsNull();
            var primary = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
            window.KeyPress(Key.C, primary | RawInputModifiers.Alt, PhysicalKey.None, null);
            window.KeyRelease(Key.C, primary | RawInputModifiers.Alt, PhysicalKey.None, null);
            await Wait.UntilAsync(() => view.PromptBox.IsFocused);
            Shortcut(window);
            await Wait.UntilAsync(() => view.Indicator is { SetupLink.IsVisible: true });
            await Assert.That(view.PromptBox.IsFocused).IsTrue();
            window.KeyPress(Key.F6, RawInputModifiers.None, PhysicalKey.None, null);
            await Wait.UntilAsync(() => window.Tabs.IsKeyboardFocusWithin);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(view.Indicator).IsNull();
            await Assert.That(window.Tabs.IsKeyboardFocusWithin).IsTrue();
            window.KeyPress(Key.F6, RawInputModifiers.Shift, PhysicalKey.None, null);
            await Wait.UntilAsync(() => view.PromptBox.IsFocused);
            await Assert.That(main.Composer.Prompt).IsEqualTo(Draft);
        }
        finally
        {
            view.DismissVoice();
            window.Close();
        }
    });

    /// <summary>Both cancellation and capture failure preserve draft text and attachments.</summary>
    /// <param name="cancel">Cancel with Escape instead of returning a provider failure.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task KeepsDraft(bool cancel) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        var view = window.FindControl<ComposerView>(ComposerName)!;
        var status = view.FindControl<TextBlock>(VoiceStatusName)!;
        var file = Path.Combine(folder.Path, "context.txt");
        await File.WriteAllTextAsync(file, Draft);
        main.Composer.AddFile(file);
        main.Composer.Prompt = Draft;
        view.Recognize = cancel ? SpeakAsync : static (_, _, _, _) => throw new InvalidOperationException("Microphone denied");
        view.FindControl<Button>(MicrophoneName)!.RaiseEvent(new(Button.ClickEvent));
        if (cancel)
        {
            await WaitForStatusAsync(status, RecordingStatus);
            var outside = window.FindControl<Button>(OutsideName)!;
            await Assert.That(outside.Focus()).IsTrue();
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(view.FindControl<StackPanel>(PanelName)!.IsVisible).IsFalse();
            await Assert.That(outside.IsFocused).IsTrue();
        }
        else
        {
            await WaitForStatusAsync(status, "Microphone denied");
            await Assert.That(view.FindControl<Button>("VoiceAction")!.IsEnabled).IsTrue();
        }

        await Assert.That(main.Composer.Prompt).IsEqualTo(Draft);
        await Assert.That(main.Composer.Attachments).HasSingleItem();
        window.Close();
    });

    /// <summary>A late transcription cannot overwrite edits or survive cancellation.</summary>
    /// <param name="edit">Whether to edit the prompt rather than cancel.</param>
    /// <param name="switchProject">Whether to move to a different project with an identical draft.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true, false)]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task DiscardsLateResult(bool edit, bool switchProject) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        var view = window.FindControl<ComposerView>(ComposerName)!;
        var status = view.FindControl<TextBlock>(VoiceStatusName)!;
        var box = view.FindControl<TextBox>(PromptName)!;
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        view.Recognize = (_, processing, _, _) =>
        {
            processing();
            return result.Task;
        };
        _ = box.Focus();
        Shortcut(window);
        await WaitForStatusAsync(status, "Transcribing");
        if (switchProject)
        {
            main.Projects.Open(new(Guid.NewGuid(), "Another project", string.Empty, [new(Guid.NewGuid(), folder.Path)]));
        }
        else if (!edit)
        {
            view.FindControl<Button>("VoiceCancel")!.RaiseEvent(new(Button.ClickEvent));
        }
        else
        {
            _ = box.Focus();
            window.KeyTextInput(Draft);
        }

        result.SetResult("Discard this");
        await Wait.UntilAsync(() => !view.IsDictating);
        await Assert.That(main.Composer.Prompt).IsEqualTo(edit ? Draft : string.Empty);
        window.Close();
    });

    /// <summary>Silence does not invoke the speech engine.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsSilence() =>
        await Assert.That(static () => LocalDictation.TranscribeAsync("missing", "model", [0, 0], CancellationToken.None)).Throws<InvalidOperationException>();

    /// <summary>Stops unconditionally after a short deadline even if the UI cannot process Escape.</summary>
    /// <param name="started">First samples arrived.</param>
    /// <param name="processing">Unused, as the recording is always discarded.</param>
    /// <param name="stop">Normal stop request.</param>
    /// <param name="cancel">Discard request.</param>
    /// <returns>No transcript.</returns>
    /// <exception cref="InvalidOperationException">Capture timed out or ended unexpectedly.</exception>
    private static async Task<string> CaptureOnlyAsync(Action started, Action processing, CancellationToken stop, CancellationToken cancel)
    {
        const int seconds = 5;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancel, deadline.Token);
        try
        {
            var audio = await Microphone.RecordAsync(started, stop, lifetime.Token);
            Array.Clear(audio);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new InvalidOperationException("No microphone data received before the test deadline.");
        }

        throw new InvalidOperationException("Capture ended before Escape.");
    }

    /// <summary>Creates a shortcut target outside the prompt.</summary>
    /// <param name="window">The test Master.</param>
    /// <param name="secondary">Whether to use an owned dialog.</param>
    /// <returns>The input window and control.</returns>
    private static (Window Source, Button Outside) InputSource(Window window, bool secondary)
    {
        if (!secondary)
        {
            return (window, window.FindControl<Button>(OutsideName)!);
        }

        var outside = new Button { Content = "Outside composer" };
        var source = new Window { Content = outside };
        source.Show(window);
        return (source, outside);
    }

    /// <summary>Observe UI changes on the dispatcher that owns the text block.</summary>
    /// <param name="status">The dictation status.</param>
    /// <param name="prefix">The expected start of the status.</param>
    /// <returns>The transition.</returns>
    private static async Task WaitForStatusAsync(TextBlock status, string prefix)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        status.PropertyChanged += Changed;
        try
        {
            if (status.Text?.StartsWith(prefix, StringComparison.Ordinal) != true)
            {
                await ready.Task.WaitAsync(Wait.Patience);
            }
        }
        finally
        {
            status.PropertyChanged -= Changed;
        }

        void Changed(object? sender, AvaloniaPropertyChangedEventArgs change)
        {
            if (change.Property == TextBlock.TextProperty && status.Text?.StartsWith(prefix, StringComparison.Ordinal) == true)
            {
                _ = ready.TrySetResult();
            }
        }
    }

    /// <summary>Emulates capture until stop or cancellation.</summary>
    /// <param name="start">Capture started.</param>
    /// <param name="processing">Transcription started.</param>
    /// <param name="stop">Stop capture.</param>
    /// <param name="cancel">Cancel the session.</param>
    /// <returns>One word without any spaces.</returns>
    private static async Task<string> SpeakAsync(Action start, Action processing, CancellationToken stop, CancellationToken cancel)
    {
        start();
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = stop.Register(stopped.SetResult);
        await stopped.Task.WaitAsync(cancel);
        processing();
        return "the";
    }

    /// <summary>Presses the composer hotkey.</summary>
    /// <param name="window">The test window.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Shortcut(Window window)
    {
        const RawInputModifiers Modifiers = RawInputModifiers.Control | RawInputModifiers.Shift;
        window.KeyPress(Key.D, Modifiers, PhysicalKey.None, null);
        window.KeyRelease(Key.D, Modifiers, PhysicalKey.None, null);
    }
}
