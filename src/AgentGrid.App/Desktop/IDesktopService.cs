// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Desktop;

/// <summary>Reads local window context and performs a single verified invocation.</summary>
internal interface IDesktopService
{
    /// <summary>Lists candidate windows.</summary>
    /// <param name="token">Owner lifetime.</param>
    /// <returns>Visible windows.</returns>
    Task<DesktopTarget[]> ListAsync(CancellationToken token);

    /// <summary>Reads a selected window for review.</summary>
    /// <param name="target">Exact window.</param>
    /// <param name="token">Owner lifetime.</param>
    /// <returns>The local preview.</returns>
    Task<DesktopCapture> CaptureAsync(DesktopTarget target, CancellationToken token);

    /// <summary>Revalidates the target and invokes one approved button.</summary>
    /// <param name="capture">Reviewed controls.</param>
    /// <param name="id">Button number.</param>
    /// <param name="token">Approval lifetime.</param>
    /// <returns>The invocation.</returns>
    Task InvokeAsync(DesktopCapture capture, int id, CancellationToken token);
}
