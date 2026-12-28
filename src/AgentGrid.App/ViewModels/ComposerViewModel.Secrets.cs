// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Security;

namespace AgentGrid.App.ViewModels;

/// <summary>Keeps recognizable credentials out of retained drafts and outgoing tasks.</summary>
internal sealed partial class ComposerViewModel
{
    /// <summary>The actionable feedback shared by draft and task operations.</summary>
    internal const string SecretWarning = "Possible secret detected. Remove or redact credentials before stashing, sending or queueing. "
        + "Request a project secret in Skills and MCP. Rotate credentials already shared.";

    /// <summary>Gets whether the composed text contains a recognizable credential.</summary>
    public bool HasSecrets => DraftSecrets.Contains(GetPrompt());

    /// <summary>Gets safe feedback without displaying any detected value.</summary>
    public string SecretStatus => HasSecrets ? SecretWarning : string.Empty;

    /// <summary>Redacts recognized values and removes source excerpts containing credentials.</summary>
    internal void RedactSecrets()
    {
        Prompt = DraftSecrets.Redact(Prompt);
        for (var index = References.Count - 1; index >= 0; index--)
        {
            if (DraftSecrets.Contains(References[index].Preview))
            {
                References.RemoveAt(index);
            }
        }

        Raise(nameof(HasSecrets));
        Raise(nameof(SecretStatus));
    }

    /// <summary>Rejects suspected credentials before any draft copy or file transfer.</summary>
    /// <exception cref="InvalidOperationException">The composed prompt contains a likely credential.</exception>
    internal void ValidateSecrets()
    {
        if (!HasSecrets)
        {
            return;
        }

        Raise(nameof(HasSecrets));
        Raise(nameof(SecretStatus));
        throw new InvalidOperationException(SecretWarning);
    }
}
