// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Mobile;

/// <summary>Answers one scoped operation.</summary>
internal sealed record MobileReply
{
    /// <summary>Gets the current pairing's permissions, omitted by older Masters.</summary>
    public MobileGrants? Grants { get; init; }

    /// <summary>Gets a safe failure message.</summary>
    public string Error { get; init; } = string.Empty;

    /// <summary>Gets whether the live message might have reached the provider without acknowledgement.</summary>
    public bool DeliveryUncertain { get; init; }

    /// <summary>Gets the current task list.</summary>
    public MobileTask[] Tasks { get; init; } = [];

    /// <summary>Gets the selected task.</summary>
    public MobileDetail? Detail { get; init; }

    /// <summary>Gets body of the message.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Gets registered device identifier.</summary>
    public string DeviceId { get; init; } = string.Empty;
}
