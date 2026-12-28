// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Mobile;

namespace AgentGrid.App.Services.Mobile;

/// <summary>Owner settings for one mobile capability.</summary>
/// <param name="Device">Public device details and permissions.</param>
/// <param name="Hash">Verifier for the device token.</param>
internal sealed record MobileRegistration(MobileDevice Device, string Hash)
{
    /// <summary>Gets the opted-in platform.</summary>
    public string Platform { get; init; } = string.Empty;

    /// <summary>Gets the private push address.</summary>
    public string Destination { get; init; } = string.Empty;
}
