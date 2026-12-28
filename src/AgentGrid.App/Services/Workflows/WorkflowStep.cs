// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Workflows;

/// <summary>A named task with optional entry conditions.</summary>
/// <param name="Name">Display name.</param>
/// <param name="Prompt">Agent instructions.</param>
/// <param name="WaitSeconds">Initial delay.</param>
/// <param name="Signal">Expected signal, or empty.</param>
/// <param name="Approval">Require explicit approval.</param>
/// <param name="Retries">Additional attempts after confirmed failures.</param>
/// <param name="Cleanup">Also execute on cancellation or refusal.</param>
internal sealed record WorkflowStep(
    string Name,
    string Prompt,
    int WaitSeconds,
    string Signal,
    bool Approval,
    int Retries,
    bool Cleanup);
