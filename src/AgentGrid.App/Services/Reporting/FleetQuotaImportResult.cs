// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Reporting;

/// <summary>The import outcome, retaining an empty sample array on failure.</summary>
/// <param name="Samples">Validated observations.</param>
/// <param name="Error">The failure description, or an empty string.</param>
internal sealed record FleetQuotaImportResult(QuotaSample[] Samples, string Error);
