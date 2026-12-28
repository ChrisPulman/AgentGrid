// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Mobile;

/// <summary>Defines the access granted to one mobile installation.</summary>
/// <param name="Id">Opaque registration identifier.</param>
/// <param name="Name">Device name.</param>
/// <param name="PairedAt">Registration time.</param>
internal sealed record MobileDevice(string Id, string Name, DateTimeOffset PairedAt)
{
    /// <summary>Gets a value indicating whether to permit file review.</summary>
    public bool MayReview { get; init; }

    /// <summary>Gets a value indicating whether to permit answering.</summary>
    public bool MayAnswer { get; init; }

    /// <summary>Gets a value indicating whether to allow follow-ups.</summary>
    public bool MayQueue { get; init; }

    /// <summary>Gets a value indicating whether to permit notifications.</summary>
    public bool Alerts { get; init; }
}
