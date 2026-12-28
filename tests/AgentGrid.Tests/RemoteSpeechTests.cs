// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Dictation;

namespace AgentGrid.Tests;

/// <summary>Checks remote dictation boundaries without contacting a transcription provider.</summary>
internal sealed class RemoteSpeechTests
{
    /// <summary>Example transcription service.</summary>
    private const string SpeechUrl = "https://speech.example/transcribe";

    /// <summary>Example model.</summary>
    private const string SpeechModel = "whisper-1";

    /// <summary>Encrypted providers and numeric loopback HTTP are accepted.</summary>
    /// <param name="endpoint">The configured transcription URL.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("https://speech.example/v1/audio/transcriptions")]
    [Arguments("http://127.0.0.1:8080/v1/audio/transcriptions")]
    [Arguments("http://[::1]:8080/v1/audio/transcriptions")]
    internal async Task AcceptsSafeEndpoint(string endpoint) =>
        await Assert.That(RemoteSpeech.Validate(endpoint, SpeechModel, string.Empty)).IsEqualTo(string.Empty);

    /// <summary>Unencrypted remote URLs and embedded secrets never reach HTTP.</summary>
    /// <param name="endpoint">An unsafe endpoint.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("http://speech.example/v1/audio/transcriptions")]
    [Arguments("http://localhost:8080/v1/audio/transcriptions")]
    [Arguments("file:///tmp/transcript")]
    [Arguments("https://user:secret@speech.example/transcribe")]
    [Arguments("https://speech.example/transcribe?token=secret")]
    [Arguments("https://speech.example/transcribe#secret")]
    [Arguments("not a URL")]
    internal async Task RejectsUnsafeEndpoint(string endpoint)
    {
        var error = RemoteSpeech.Validate(endpoint, SpeechModel, string.Empty);
        await Assert.That(error.Length > 0).IsTrue();
        await Assert.That(error.Contains("secret", StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>Only dedicated environment variable names can select credentials.</summary>
    /// <param name="variable">The environment variable name.</param>
    /// <param name="valid">Whether it is permitted.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("AGENTGRID_TRANSCRIPTION_TOKEN", true)]
    [Arguments("AGENTGRID_TRANSCRIPTION_", false)]
    [Arguments("OPENAI_API_KEY", false)]
    [Arguments("PATH", false)]
    [Arguments("AGENTGRID_TRANSCRIPTION_TOKEN\r\n", false)]
    internal async Task RestrictsCredentialLookup(string variable, bool valid) =>
        await Assert.That(RemoteSpeech.Validate(SpeechUrl, SpeechModel, variable).Length == 0).IsEqualTo(valid);

    /// <summary>Empty model identifiers and control characters fail configuration checks.</summary>
    /// <param name="model">The model identifier.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("")]
    [Arguments(" ")]
    [Arguments("model\r\nsecret")]
    internal async Task RejectsInvalidModel(string model) =>
        await Assert.That(RemoteSpeech.Validate(SpeechUrl, model, string.Empty).Length > 0).IsTrue();

    /// <summary>Invalid PCM never starts an upload.</summary>
    /// <param name="length">The number of zero sample bytes.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(VoiceClip.MaximumAudioBytes + 2)]
    internal async Task RejectsInvalidAudio(int length) =>
        await Assert.That(() => RemoteSpeech.SendAsync(SpeechUrl, SpeechModel, string.Empty, new byte[length], CancellationToken.None)).Throws<InvalidOperationException>();

    /// <summary>Cancellation discards the operation before validating or uploading audio.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HonorsCancellation() =>
        await Assert.That(static () => RemoteSpeech.SendAsync("invalid", string.Empty, string.Empty, [1, 0], new(true))).Throws<OperationCanceledException>();
}
