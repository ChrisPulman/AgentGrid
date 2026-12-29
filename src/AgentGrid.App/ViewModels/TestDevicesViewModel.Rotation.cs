// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.Core.Client;
using Avalonia.Media.Imaging;

namespace AgentGrid.App.ViewModels;

/// <summary>Checks the displayed frame after a rotation request without overriding app preferences.</summary>
internal sealed partial class TestDevicesViewModel
{
    /// <summary>Allows the window manager and the app time to animate a rotation.</summary>
    private static readonly TimeSpan _rotationGrace = TimeSpan.FromSeconds(2);

    /// <summary>Stops covering the live image even when the app remains locked.</summary>
    private static readonly TimeSpan _noticeDuration = TimeSpan.FromSeconds(8);

    /// <summary>Orientation requested on this connection, if still awaiting a matching frame.</summary>
    private string? _orientation;

    /// <summary>Monotonic time at which the device accepted the request.</summary>
    private long _rotationStarted;

    /// <summary>First frame with an explanation, independent of capture latency.</summary>
    private long? _noticeStarted;

    /// <summary>Gets an explanation when the displayed orientation stays unchanged.</summary>
    public string RotationNotice { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Tracks only accepted rotations belonging to the current connection.</summary>
    /// <param name="client">Device receiving the action.</param>
    /// <param name="command">Approved action.</param>
    /// <returns>The operation acknowledgement, without claiming the app has rotated.</returns>
    private string TrackRotation(IDeviceConnection client, string command)
    {
        if (client != _client || command is not ("portrait" or "landscape"))
        {
            return "OK Action completed.";
        }

        _orientation = command;
        _rotationStarted = Stopwatch.GetTimestamp();
        _noticeStarted = null;
        RotationNotice = string.Empty;
        return "OK Rotation requested. Apps may lock orientation. Request a new frame to verify.";
    }

    /// <summary>Observes fresh frames only. A disconnect clears any pending rotation.</summary>
    /// <param name="image">The new displayed frame, or null on disconnect.</param>
    private void CheckRotation(Bitmap? image)
    {
        if (_orientation is null)
        {
            return;
        }

        if (image is null || MatchesOrientation(image) || (_noticeStarted is { } since && Stopwatch.GetElapsedTime(since) >= _noticeDuration))
        {
            _orientation = null;
            RotationNotice = string.Empty;
            return;
        }

        if (_noticeStarted is not null || Stopwatch.GetElapsedTime(_rotationStarted) < _rotationGrace)
        {
            return;
        }

        _noticeStarted = Stopwatch.GetTimestamp();
        RotationNotice = $"The screen hasn’t switched to {_orientation}. This app may lock rotation. Try a screen that supports both orientations.";
    }

    /// <summary>Compares the requested orientation with the visible pixel dimensions.</summary>
    /// <param name="image">The new frame.</param>
    /// <returns>Whether the requested orientation is on screen.</returns>
    private bool MatchesOrientation(Bitmap image) => _orientation == "landscape"
        ? image.PixelSize.Width > image.PixelSize.Height
        : image.PixelSize.Height > image.PixelSize.Width;
}
