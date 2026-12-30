// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Dictation;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;
using SDL3;

namespace AgentGrid.Tests;

/// <summary>Exercises device routing and the native driver without recording people.</summary>
[NotInParallel]
internal sealed class MicrophoneTests
{
    /// <summary>Only unambiguous selections can open an input.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ResolvesInput()
    {
        const string duplicate = "Front";
        string[] names = ["USB headset", duplicate, duplicate];
        await Assert.That(Microphone.Index("USB headset", names)).IsEqualTo(0);
        await Assert.That(Microphone.Index("2", names)).IsEqualTo(names.Length - 1);
        foreach (var invalid in new[] { "-1", "3", "Unknown", duplicate })
        {
            await Assert.That(() => Microphone.Index(invalid, names)).Throws<InvalidOperationException>();
        }
    }

    /// <summary>Stop before consent does not open any devices.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task EarlyStop()
    {
        var result = await Microphone.RecordAsync(static () => throw new InvalidOperationException(), new(true), CancellationToken.None);
        await Assert.That(result).IsEmpty();
    }

    /// <summary>Capture, cancel and stop playback through the real SDL dummy driver.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task NativeRoundTrip() => HeadlessApp.RunAsync(static async () =>
    {
        if (Environment.GetEnvironmentVariable("SDL_AUDIO_DRIVER") != "dummy")
        {
            Skip.Test("Use SDL_AUDIO_DRIVER=dummy for virtual microphone and output checks.");
            return;
        }

        var names = Microphone.Inputs();
        await Assert.That(SDL.GetCurrentAudioDriver()).IsEqualTo("dummy");
        await Assert.That(names.Length).IsGreaterThan(0);
        var previous = Microphone.Selection;
        try
        {
            Microphone.Selection = names[0];
            const int TimeoutSeconds = 10;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(TimeoutSeconds));
            using var stop = new CancellationTokenSource();
            var samples = await Microphone.RecordAsync(stop.Cancel, stop.Token, deadline.Token);
            await Assert.That(samples.Length).IsGreaterThan(0);
            await Assert.That(Array.Exists(samples, static sample => sample != 0)).IsFalse();
            Microphone.Selection = string.Empty;
            using var discard = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
            await Assert.That(() => Microphone.RecordAsync(discard.Cancel, CancellationToken.None, discard.Token)).Throws<OperationCanceledException>();
            await NativeAudio.PlayAsync(samples, deadline.Token);
            await ReviewPlaybackAsync(names);
        }
        finally
        {
            Microphone.Selection = previous;
        }
    });

    /// <summary>Switches inputs and stops playback without losing the draft.</summary>
    /// <param name="names">Virtual device names.</param>
    /// <returns>The test.</returns>
    private static async Task ReviewPlaybackAsync(string[] names)
    {
        using var source = new VoiceClip(new byte[VoiceClip.MaximumAudioBytes]);
        using var model = new VoiceViewModel("Audio", true);
        var window = new VoiceWindow(model);
        window.Show();
        try
        {
            var input = window.FindControl<ComboBox>("InputBox")!;
            input.IsDropDownOpen = true;
            await Wait.UntilAsync(() => input.ItemCount > 1);
            input.SelectedIndex = 1;
            input.IsDropDownOpen = false;
            await Assert.That(Microphone.Selection).IsEqualTo(names[0]);
            await model.LoadAsync(source.Path);
            model.Transcript = "Keep my draft";
            var button = window.FindControl<Button>("PlayButton")!;
            button.RaiseEvent(new(Button.ClickEvent));
            await Wait.UntilAsync(() => model.Playing);
            await Assert.That(button.IsEffectivelyEnabled).IsTrue();
            await Assert.That(button.Content).IsEqualTo("Stop playback");
            await Pictures.SaveAsync(window, "voice-playing");
            button.RaiseEvent(new(Button.ClickEvent));
            await Wait.UntilAsync(() => !model.Busy);
            await Assert.That(model.Status).IsEqualTo("Playback stopped.");
            await Assert.That(model.CanAttach).IsTrue();
            await Assert.That(model.Transcript).IsEqualTo("Keep my draft");
            await Assert.That(button.Content).IsEqualTo("Play clip");
        }
        finally
        {
            window.Close();
        }
    }
}
