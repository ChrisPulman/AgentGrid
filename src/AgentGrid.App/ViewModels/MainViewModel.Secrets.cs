// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Security;

namespace AgentGrid.App.ViewModels;

/// <summary>Rejects recognizable pasted credentials on task submission and queued replay.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Checks whether a draft is ready for a new submission.</summary>
    /// <param name="prompt">The composed text.</param>
    /// <returns>Whether a send operation may proceed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool CanSubmit(string prompt) => !RejectSecrets(prompt) && prompt.Length > 0 && !IsSending;

    /// <summary>Reports a safe actionable error before a prompt leaves this computer.</summary>
    /// <param name="prompt">The complete outgoing text.</param>
    /// <returns>Whether the operation must stop.</returns>
    private bool RejectSecrets(string prompt)
    {
        if (!DraftSecrets.Contains(prompt))
        {
            return false;
        }

        Error = ComposerViewModel.SecretWarning;
        return true;
    }
}
