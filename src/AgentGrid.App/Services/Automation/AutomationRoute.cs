// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services.Automation;

/// <summary>Persisted scope and next scheduled occurrence.</summary>
/// <param name="Id">Route identifier.</param>
/// <param name="Rule">Trigger.</param>
/// <param name="Template">Captured task scope.</param>
/// <param name="Enabled">Whether to dispatch.</param>
/// <param name="Due">Next scheduled instant.</param>
internal sealed record AutomationRoute(
    Guid Id,
    AutomationRule Rule,
    TaskRequest Template,
    bool Enabled,
    DateTimeOffset Due);
