// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Desktop;

/// <summary>Keeps the reviewed pixels and actions together.</summary>
/// <param name="Target">The target.</param>
/// <param name="Png">The png.</param>
/// <param name="Context">The context.</param>
/// <param name="Buttons">The buttons.</param>
internal sealed record DesktopCapture(DesktopTarget Target, byte[] Png, string Context, DesktopButton[] Buttons);
