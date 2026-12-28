// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services.Workflows;

/// <summary>Routes workflow children through the Master's authenticated connections.</summary>
internal interface IWorkflowHost
{
    /// <summary>Captures a pinned task scope.</summary>
    /// <param name="prompt">Initial prompt.</param>
    /// <returns>The approved task settings.</returns>
    TaskRequest Capture(string prompt);

    /// <summary>Checks the scope against current settings.</summary>
    /// <param name="template">Pinned task settings.</param>
    /// <returns>Empty when allowed, otherwise a reason.</returns>
    string Validate(TaskRequest template);

    /// <summary>Submits an already journaled child.</summary>
    /// <param name="request">The child task.</param>
    /// <returns>Whether the connection accepted the request.</returns>
    bool StartChild(TaskRequest request);

    /// <summary>Reads an existing task without submitting it.</summary>
    /// <param name="request">The child task.</param>
    /// <returns>The latest state.</returns>
    WorkflowObservation Observe(TaskRequest request);

    /// <summary>Requests a stop.</summary>
    /// <param name="request">The child task.</param>
    void CancelChild(TaskRequest request);

    /// <summary>Shows a child conversation.</summary>
    /// <param name="taskId">The task identifier.</param>
    void OpenChild(Guid taskId);
}
