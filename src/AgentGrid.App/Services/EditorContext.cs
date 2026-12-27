// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>The exact editor snapshot approved by the user.</summary>
/// <param name="ProjectId">The explicitly matched project.</param>
/// <param name="HostId">The local source host.</param>
/// <param name="Root">The local project root.</param>
/// <param name="Path">The relative file reference.</param>
/// <param name="FirstLine">The one-based selection start.</param>
/// <param name="Text">Only the selected text.</param>
/// <param name="Prompt">The user's instruction.</param>
/// <param name="TaskId">An existing task or an empty identifier.</param>
/// <param name="IsDirty">Whether this is an unsaved snapshot.</param>
/// <param name="IsTrusted">Whether the editor trusts this project.</param>
internal sealed record EditorContext(Guid ProjectId, Guid HostId, string Root, string Path, int FirstLine, string Text, string Prompt, Guid TaskId, bool IsDirty, bool IsTrusted)
{
    /// <summary>The largest selected text snapshot.</summary>
    internal const int MaxSelection = 131_072;

    /// <summary>The largest task instruction.</summary>
    internal const int MaxPrompt = 16_384;

    /// <summary>Checks the bounded selection and project-relative path before any dispatch.</summary>
    /// <exception cref="InvalidOperationException">The editor context is unsafe or incomplete.</exception>
    internal void Validate()
    {
        ValidateIdentity();
        if (string.IsNullOrWhiteSpace(Prompt) || FirstLine < 1 || Text is not { Length: > 0 and <= MaxSelection } || Prompt.Length > MaxPrompt)
        {
            throw new InvalidOperationException("Choose a bounded selection and write a task instruction.");
        }

        ValidatePath();
    }

    /// <summary>Creates the exact context block shown by both editor clients.</summary>
    /// <returns>The reviewed prompt.</returns>
    internal string Preview() => $"{Prompt}\n\n[Editor source {Path}#L{FirstLine} | {(IsDirty ? "unsaved snapshot" : "saved snapshot")}]\n{Text}\n[End of editor source]";

    /// <summary>Requires an explicit trusted project and host.</summary>
    /// <exception cref="InvalidOperationException">The identity is incomplete.</exception>
    private void ValidateIdentity()
    {
        if (!IsTrusted || ProjectId == Guid.Empty || HostId == Guid.Empty || string.IsNullOrWhiteSpace(Root) || !System.IO.Path.IsPathFullyQualified(Root))
        {
            throw new InvalidOperationException("Trust the project and choose its matched local folder and host.");
        }
    }

    /// <summary>Rejects ambiguous or escaping relative file references.</summary>
    /// <exception cref="InvalidOperationException">The path is unsafe.</exception>
    private void ValidatePath()
    {
        if (string.IsNullOrWhiteSpace(Path) || System.IO.Path.IsPathRooted(Path) || Path.Contains('\\') || Path.Contains(':')
            || Array.Exists(Path.Split('/'), static part => part is "" or "." or ".." || part.Equals(".git", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Trust the project and choose a bounded selection inside its matched local folder.");
        }
    }
}
