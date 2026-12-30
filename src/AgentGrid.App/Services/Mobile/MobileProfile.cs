// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Mobile;

/// <summary>Private owner state. Pairing codes and plaintext access credentials are never persisted.</summary>
internal sealed record MobileProfile
{
    /// <summary>Gets the explicitly enabled private address.</summary>
    public string Address { get; init; } = string.Empty;

    /// <summary>Gets the listener port.</summary>
    public int Port { get; init; }

    /// <summary>Gets the optional local Firebase service-account path; credential contents are never copied.</summary>
    public string FirebaseServiceAccountPath { get; init; } = string.Empty;

    /// <summary>Gets approved phone registrations.</summary>
    public MobileRegistration[] Registrations { get; init; } = [];

    /// <summary>Gets stable follow-up receipts including uncertain deliveries.</summary>
    public MobileReceipt[] Receipts { get; init; } = [];
}
