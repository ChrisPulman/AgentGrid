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

namespace AgentGrid.Tests;

/// <summary>Exercises the real composer without opening the test machine's microphone.</summary>
[NotInParallel]
internal sealed class DictationTests
{
    /// <summary>The composer in the main window.</summary>
    private const string ComposerName = "Composer";

    /// <summary>The live status in the composer.</summary>
    private const string VoiceStatusName = "VoiceStatus";

    /// <summary>The microphone button and its accessible name.</summary>
    private const string MicrophoneName = "Dictate";

    /// <summary>The text on either side of the caret.</summary>
    private const string Draft = "Review tests";

    /// <summary>The shortcut works in both themes, with consent before capture and an editable result.</summary>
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
        var box = view.FindControl<TextBox>("PromptBox")!;
        var mic = view.FindControl<Button>(MicrophoneName)!;
        var status = view.FindControl<TextBlock>(VoiceStatusName)!;
        await Assert.That(AutomationProperties.GetName(mic)).IsEqualTo(MicrophoneName);
        view.Recognize = SpeakAsync;
        _ = box.Focus();
        window.KeyTextInput(Draft);
        box.CaretIndex = Draft.IndexOf(' ') + 1;
        Shortcut(window);
        await Assert.That(status.Text).Contains("Audio stays in memory");
        await Pictures.SaveAsync(window, $"dictate-setup-{theme}");
        Shortcut(window);
        await WaitForStatusAsync(status, "Recording");
        await Pictures.SaveAsync(window, $"dictate-recording-{theme}");
        Shortcut(window);
        await Wait.UntilAsync(() => main.Composer.Prompt == "Review the tests");
        await Assert.That(box.CaretIndex).IsEqualTo("Review the ".Length);
        await Assert.That(main.Selected).IsNull();
        window.KeyTextInput("unit ");
        await Assert.That(box.Text).IsEqualTo("Review the unit tests");
        window.Close();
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
        view.FindControl<Button>("VoiceAction")!.RaiseEvent(new(Button.ClickEvent));
        if (cancel)
        {
            await WaitForStatusAsync(status, "Recording");
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(view.FindControl<StackPanel>("VoicePanel")!.IsVisible).IsFalse();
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
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task DiscardsLateResult(bool edit) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        var view = window.FindControl<ComposerView>(ComposerName)!;
        var status = view.FindControl<TextBlock>(VoiceStatusName)!;
        var box = view.FindControl<TextBox>("PromptBox")!;
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        view.Recognize = (_, processing, _, _) =>
        {
            processing();
            return result.Task;
        };
        _ = box.Focus();
        Shortcut(window);
        Shortcut(window);
        await WaitForStatusAsync(status, "Transcribing");
        if (!edit)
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
