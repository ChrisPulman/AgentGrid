// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Dictation;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;

namespace AgentGrid.Tests;

/// <summary>Verifies staging and cleanup without accessing a microphone.</summary>
[NotInParallel]
internal sealed class VoiceEditorTests
{
    /// <summary>Changing a model invalidates an unsent audio review.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReviewIsRevocable()
    {
        using var source = new VoiceClip([1, 0]);
        using var model = new VoiceViewModel("Note", false) { Endpoint = "https://example.test/audio", Model = "speech", Remote = true };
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

    /// <summary>Verifies one approved multipart request against an isolated local endpoint.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UploadRequiresReview()
    {
        const int success = 200;
        using var source = new VoiceClip([1, 0]);
        using var model = new VoiceViewModel("Note", false) { Model = "speech", Remote = true };
        await model.LoadAsync(source.Path);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        model.Endpoint = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/audio";
        await model.PrepareAsync();
        var early = listener.Pending();
        var sending = model.SendAsync();
        var captured = await GenerationTransportTests.RespondAsync(listener, success, """{"text":"Reviewed words"}""");
        await sending;
        await Assert.That(early).IsFalse();
        await Assert.That(captured.Headers).Contains("multipart/form-data");
        await Assert.That(captured.Body).Contains("recording.wav");
        await Assert.That(captured.Body).Contains("RIFF");
        await Assert.That(captured.Body).Contains(model.Model);
        await Assert.That(model.Transcript).IsEqualTo("Reviewed words");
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
            composer.AttachVoice(model.Clip!.Path);
            model.Discard();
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

    /// <summary>Existing feedback survives insertion and overlong text.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PreservesEditor() => HeadlessApp.RunAsync(static async () =>
    {
        var editor = new TextBox { Text = "Existing" };
        VoiceEditor.Insert(editor, "feedback");
        await Assert.That(editor.Text).IsEqualTo("Existing feedback");
        editor.MaxLength = editor.Text!.Length;
        VoiceEditor.Insert(editor, "extra");
        await Assert.That(editor.Text).IsEqualTo("Existing feedback");
    });
}
