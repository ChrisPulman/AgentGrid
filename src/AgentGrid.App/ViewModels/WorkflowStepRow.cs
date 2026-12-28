// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>An editable step before a durable workflow is started.</summary>
internal sealed class WorkflowStepRow : ViewModel
{
    /// <summary>Gets or sets the step name.</summary>
    public string Name { get; set => Set(ref field, value); } = "New step";

    /// <summary>Gets or sets the child task prompt.</summary>
    public string Prompt { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the delay in seconds.</summary>
    public int WaitSeconds { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the exact signal required.</summary>
    public string Signal { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets whether approval is required.</summary>
    public bool Approval { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the retry limit.</summary>
    public int Retries { get; set => Set(ref field, value); }

    /// <summary>Gets or sets whether this is a cleanup step.</summary>
    public bool Cleanup { get; set => Set(ref field, value); }
}
