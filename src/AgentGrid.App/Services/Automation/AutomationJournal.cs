// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Automation;

/// <summary>Private profile snapshot of routes and history.</summary>
/// <param name="Revision">Unique save version.</param>
/// <param name="Routes">Pinned routes.</param>
/// <param name="Deliveries">Delivery ledger.</param>
internal sealed record AutomationJournal(
    Guid Revision,
    AutomationRoute[] Routes,
    AutomationDelivery[] Deliveries);
