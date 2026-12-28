// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Workflows;

namespace AgentGrid.App.ViewModels;

/// <summary>A readable timeline entry with a one-based step label.</summary>
/// <param name="item">Durable transition.</param>
/// <param name="name">Step label.</param>
internal sealed class WorkflowEventRow(WorkflowEvent item, string name)
{
    /// <summary>Gets the durable transition.</summary>
    public WorkflowEvent Item { get; } = item;

    /// <summary>Gets the local transition time.</summary>
    public string Time => Item.At.ToLocalTime().ToString("g", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Gets the human-readable step number.</summary>
    public string Step => $"{Item.Index + 1}. {name}";
}
