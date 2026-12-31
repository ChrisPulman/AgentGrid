// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Dictation;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;

namespace AgentGrid.Tests;

/// <summary>Verifies staging and cleanup without accessing a microphone.</summary>
[NotInParallel]
internal sealed class VoiceEditorTests
{
    /// <summary>Inert review destination.</summary>
    private const string ExampleEndpoint = "https://example.test/audio";

    /// <summary>Speech model identifier used in upload reviews.</summary>
    private const string SpeechModel = "speech";

    /// <summary>Changing a model invalidates an unsent audio review.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReviewIsRevocable()
    {
        using var source = new VoiceClip([1, 0]);
        using var model = new VoiceViewModel("Note", false) { Endpoint = ExampleEndpoint, Model = SpeechModel, Remote = true };
        await model.LoadAsync(source.Path);
        await Assert.That(model.CanAttach).IsFalse();
        await model.PrepareAsync();
        await Assert.That(model.HasReview).IsTrue();
        await Assert.That(model.Review).Contains(model.Endpoint);
        model.Model = string.Empty;
        await Assert.That(model.HasReview).IsFalse();
        await model.PrepareAsync();
        await Assert.That(model.Status).Contains("model");
        var path = model.Clip!.Path;
        model.Discard();
        await Assert.That(File.Exists(path)).IsFalse();
        await Assert.That(File.Exists(source.Path)).IsTrue();
    }

    /// <summary>Clip changes invalidate upload consent without removing the editable text.</summary>
    /// <returns>The replacement, discard and disposal checks.</returns>
    [Test]
    internal async Task RetainTranscript()
    {
        const string draft = "Edited review feedback";
        using var first = new VoiceClip([1, 0]);
        using var next = new VoiceClip([0, 1]);
        using var model = new VoiceViewModel("Note", false) { Remote = true, Endpoint = ExampleEndpoint, Model = SpeechModel };
        await model.LoadAsync(first.Path);
        model.Transcript = draft;
        await model.PrepareAsync();
        await Assert.That(model.HasReview).IsTrue();
        var original = model.Clip!.Path;
        await model.LoadAsync(next.Path);
        await Assert.That(File.Exists(original)).IsFalse();
        await Assert.That(model.HasReview).IsFalse();
        await Assert.That(model.Transcript).IsEqualTo(draft);
        await model.PrepareAsync();
        await Assert.That(model.HasReview).IsTrue();
        var replacement = model.Clip!.Path;
        model.Discard();
        await Assert.That(model.HasReview).IsFalse();
        await Assert.That(File.Exists(replacement)).IsFalse();
        await Assert.That(model.Transcript).IsEqualTo(draft);
        await Assert.That(model.CanAccept).IsTrue();
        await Assert.That(model.CanAttach).IsFalse();
    }

    /// <summary>Verifies one approved multipart request against an isolated local endpoint.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UploadRequiresReview()
    {
        const int success = 200;
        using var source = new VoiceClip([1, 0]);
        using var model = new VoiceViewModel("Note", false) { Model = SpeechModel, Remote = true };
        await model.LoadAsync(source.Path);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        model.Endpoint = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/audio";
        await model.PrepareAsync();
        model.Transcript = "My edits";
        var early = listener.Pending();
        var sending = model.SendAsync();
        var captured = await GenerationTransportTests.RespondAsync(listener, success, """{"text":"Reviewed words"}""");
        await sending;
        await Assert.That(early).IsFalse();
        await Assert.That(captured.Headers).Contains("multipart/form-data");
        await Assert.That(captured.Body).Contains("recording.wav");
        await Assert.That(captured.Body).Contains("RIFF");
        await Assert.That(captured.Body).Contains(model.Model);
        await Assert.That(model.Transcript).IsEqualTo($"My edits{Environment.NewLine}Reviewed words");
        await Assert.That(model.HasReview).IsFalse();
    }

    /// <summary>A temporary recording is copied only on attachment and removed with the draft.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReviewAndAttach() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var composer = new ComposerViewModel(folder.Path);
        using var source = new VoiceClip([1, 0]);
        using var model = new VoiceViewModel("Review task audio", true);
        var window = new VoiceWindow(model);
        window.Show();
        try
        {
            await Assert.That(model.Remote).IsFalse();
            await Assert.That(model.CanAttach).IsFalse();
            await model.LoadAsync(source.Path);
            await Assert.That(model.CanAttach).IsTrue();
            model.Transcript = "  Note  \n\n  here ";
            model.Cleanup();
            await Assert.That(model.Transcript).IsEqualTo($"Note{Environment.NewLine}here");
            await Pictures.SaveAsync(window, "voice-review");
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            await Pictures.SaveAsync(window, "voice-compact");
            var notice = window.FindControl<TextBlock>("AttachmentNotice")!;
            await Assert.That(notice.IsEffectivelyVisible).IsTrue();
            await Assert.That(window.FindControl<Button>("AttachButton")!.Focus()).IsTrue();
            var insert = window.FindControl<Button>("InsertButton")!;
            await Assert.That(insert.IsEffectivelyVisible).IsTrue();
            await Assert.That(insert.IsEnabled).IsTrue();
            composer.AttachVoice(model.Clip!.Path);
            model.Discard();
            await Assert.That(insert.IsEnabled).IsTrue();
            await Assert.That(window.FindControl<TextBlock>("AttachmentNotice")!.IsVisible).IsFalse();
            var item = composer.Attachments[0];
            await Assert.That(item.MediaType).IsEqualTo("audio/wav");
            await Assert.That(File.Exists(item.FilePath)).IsTrue();
            item.Remove();
            await Assert.That(File.Exists(item.FilePath)).IsFalse();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Keyboard review discloses the destination before the separate Send action.</summary>
    /// <returns>The compact review state without uploading any audio.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CompactUploadReview() => HeadlessApp.RunAsync(static async () =>
    {
        using var theme = new ThemeService(Application.Current!, ThemeChoice.Dark);
        using var source = new VoiceClip([1, 0]);
        using var model = new VoiceViewModel("Review task audio", true) { Remote = true, Model = SpeechModel, Endpoint = ExampleEndpoint };
        await model.LoadAsync(source.Path);
        var window = new VoiceWindow(model);
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        window.Show();
        try
        {
            var review = window.FindControl<Button>("ReviewButton")!;
            await Assert.That(review.Focus()).IsTrue();
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
            await Wait.UntilAsync(() => model.HasReview);
            await Pictures.SaveAsync(window, "voice-upload-review");
            var disclosure = window.FindControl<SelectableTextBlock>("UploadDisclosure")!;
            await Assert.That(disclosure.IsFocused).IsTrue();
            await Assert.That(disclosure.Text).Contains(model.Endpoint);
            var scroll = window.FindControl<ScrollViewer>("ReviewScroll")!;
            var top = disclosure.TranslatePoint(default, scroll)!.Value.Y;
            await Assert.That(top).IsGreaterThanOrEqualTo(0D);
            await Assert.That(top + disclosure.Bounds.Height).IsLessThanOrEqualTo(scroll.Bounds.Height);
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.Tab, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(window.FindControl<Button>("SendButton")!.IsFocused).IsTrue();
            model.Model = string.Empty;
            await Assert.That(model.HasReview).IsFalse();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Reviewed text uses the captured caret and never destroys an existing selection.</summary>
    /// <param name="before">Draft to the left of the insertion point.</param>
    /// <param name="after">Draft to the right of the insertion point.</param>
    /// <param name="expected">Result with automatic separators.</param>
    /// <param name="select">Whether the prefix is selected in reverse.</param>
    /// <returns>The modal interaction.</returns>
    [Test]
    [Arguments("Existing", "", "Existing feedback", false)]
    [Arguments("Review", "today", "Review feedback today", false)]
    [Arguments("Review ", "today", "Review feedback today", true)]
    [Arguments("", "requested", "feedback requested", false)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PreservesEditor(string before, string after, string expected, bool select) => HeadlessApp.RunAsync(async () =>
    {
        const string Speech = "feedback";
        var editor = new TextBox { Text = before + after, MaxLength = expected.Length };
        var owner = new Window { Content = editor };
        owner.Show();
        try
        {
            _ = editor.Focus();
            editor.CaretIndex = before.Length;
            if (select)
            {
                editor.SelectionStart = before.Length;
                editor.SelectionEnd = 0;
            }

            var review = VoiceEditor.OpenAsync(editor, "Review");
            await Wait.UntilAsync(() => owner.OwnedWindows.Count == 1);
            var dialog = owner.OwnedWindows[0];
            var model = (VoiceViewModel)dialog.DataContext!;
            var insert = dialog.FindControl<Button>("InsertButton")!;
            model.Transcript = $"{Speech}!";
            await Assert.That(model.CanAccept).IsFalse();
            await Assert.That(model.LimitMessage).IsNotEmpty();
            model.Transcript = $"   {Speech}   ";
            await Assert.That(model.CanAccept).IsFalse();
            await Assert.That(model.CanCleanUp).IsTrue();
            dialog.FindControl<Button>("CleanupButton")!.RaiseEvent(new(Button.ClickEvent));
            await Assert.That(model.Transcript).IsEqualTo(Speech);
            await Assert.That(model.CanAccept).IsTrue();
            await Assert.That(model.LimitMessage).IsEmpty();
            insert.RaiseEvent(new(Button.ClickEvent));
            await review.WaitAsync(Wait.Patience);
            await Assert.That(editor.Text).IsEqualTo(expected);
            await Assert.That(editor.CaretIndex).IsEqualTo(expected.Length - after.Length);
            await Assert.That(editor.IsFocused).IsTrue();
        }
        finally
        {
            owner.Close();
        }
    });
}
