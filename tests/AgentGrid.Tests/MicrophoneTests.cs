// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Dictation;

namespace AgentGrid.Tests;

/// <summary>Tests shell-free local microphone selection and device diagnostics.</summary>
internal sealed class MicrophoneTests
{
    /// <summary>Each backend selects only an audio source.</summary>
    /// <param name="backend">The backend.</param>
    /// <param name="device">The explicit device or default selection.</param>
    /// <param name="expected">The FFmpeg input argument.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("dshow", "Desk microphone", "audio=Desk microphone")]
    [Arguments("avfoundation", null, ":default")]
    [Arguments("avfoundation", "2", ":2")]
    [Arguments("pulse", null, "default")]
    [Arguments("pulse", "my input; unsafe", "my input; unsafe")]
    internal async Task SelectsLocalAudio(string backend, string? device, string expected)
    {
        var info = Microphone.CaptureInfo("ffmpeg", backend, device);
        var index = info.ArgumentList.IndexOf("-i");
        await Assert.That(info.ArgumentList[index + 1]).IsEqualTo(expected);
        await Assert.That(info.UseShellExecute).IsFalse();
        await Assert.That(info.ArgumentList[^1]).IsEqualTo("pipe:1");
        await Assert.That(info.ArgumentList.Contains("16000")).IsTrue();
        await Assert.That(info.ArgumentList.Contains("pcm_s16le")).IsTrue();
    }

    /// <summary>Device selection skips video devices and alternative names.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SelectsFirstAudioDevice()
    {
        const string Listing = "[dshow] \"Webcam\" (video)\n[dshow] Alternative name \"video-id\"\n[dshow] \"Desk microphone\" (audio)\n[dshow] \"Other microphone\" (audio)";
        await Assert.That(Microphone.ParseWindowsDevice(Listing)).IsEqualTo("Desk microphone");
    }

    /// <summary>Older FFmpeg audio section headers are supported.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReadsOlderDeviceListing()
    {
        const string Listing = "[dshow] DirectShow video devices\n[dshow] \"Camera\"\n[dshow] DirectShow audio devices\n[dshow] Alternative name \"id\"\n[dshow] \"Microphone\"";
        await Assert.That(Microphone.ParseWindowsDevice(Listing)).IsEqualTo("Microphone");
    }

    /// <summary>Missing audio hardware has no invented fallback device name.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DoesNotSelectVideoDevice() => await Assert.That(Microphone.ParseWindowsDevice("[dshow] \"Camera\" (video)")).IsNull();
}
