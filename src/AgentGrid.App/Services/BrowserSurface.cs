// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Binds a static page and limits to one isolated listener.</summary>
/// <param name="Html">Shell markup.</param>
/// <param name="Script">Local script.</param>
/// <param name="Style">Local stylesheet.</param>
/// <param name="BodyLimit">Encoded form byte limit.</param>
/// <param name="Accepted">Confirmation for the sender.</param>
internal sealed record BrowserSurface(string Html, string Script, string Style, int BodyLimit, string Accepted)
{
    /// <summary>Maximum task action size.</summary>
    private const int ControlLimit = 16_384;

    /// <summary>Maximum encoded guest form size.</summary>
    private const int GuestLimit = 1_100_000;

    /// <summary>Gets the existing task controller.</summary>
    internal static BrowserSurface Control { get; } = new(BrowserPage.Html, BrowserPage.Script, BrowserPage.Style, ControlLimit, "Action sent. Refresh to see current state.");

    /// <summary>Gets the moderated guest surface, allowing for URL-encoded base64.</summary>
    internal static BrowserSurface Guest { get; } = new(GuestPage.Html, GuestPage.Script, GuestPage.Style, GuestLimit, "Sent for owner review.");
}
