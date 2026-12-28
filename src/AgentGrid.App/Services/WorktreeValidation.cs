// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;

namespace AgentGrid.App.Services;

/// <summary>Validates bounded plain settings and exact local registry identities.</summary>
internal static class WorktreeValidation
{
    /// <summary>The maximum stored local path length.</summary>
    private const int MaximumPath = 4_096;

    /// <summary>The maximum stored reference or branch name.</summary>
    private const int MaximumReference = 256;

    /// <summary>The maximum text retained in each optional configuration field.</summary>
    private const int MaximumScript = 16 * 1024;

    /// <summary>Rejects unpaired UTF-16 surrogates before serialization.</summary>
    private static readonly UTF8Encoding _utf8 = new(false, true);

    /// <summary>Gets the local filesystem's exact normalized path comparison.</summary>
    internal static StringComparer Paths { get; } = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Normalizes a fully qualified path without following links or requiring a removed checkout to exist.</summary>
    /// <param name="path">The local path.</param>
    /// <returns>The canonical lexical path.</returns>
    /// <exception cref="ArgumentException">The path is relative, traversing or malformed.</exception>
    internal static string PathKey(string path)
    {
        RequireText(path, MaximumPath, false);
        if (!Path.IsPathFullyQualified(path) || path.StartsWith("\\\\", StringComparison.Ordinal))
        {
            throw new ArgumentException("Choose an absolute local project or checkout path.", nameof(path));
        }

        foreach (var segment in path.AsSpan().SplitAny("/\\"))
        {
            var part = path.AsSpan()[segment];
            if (part.SequenceEqual(".".AsSpan()) || part.SequenceEqual("..".AsSpan()))
            {
                throw new ArgumentException("Worktree registry paths cannot contain traversal segments.", nameof(path));
            }
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    /// <summary>Checks all option fields without interpreting or executing their command text.</summary>
    /// <param name="options">The reviewed configuration.</param>
    /// <exception cref="ArgumentException">The configuration contains invalid or oversized text.</exception>
    internal static void Options(WorktreeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Reference(options.BaseRef);
        RequireText(options.Setup, MaximumScript, true);
        RequireText(options.Teardown, MaximumScript, true);
        RequireText(options.Scripts, MaximumScript, true);
        RequireText(options.Copies, MaximumScript, true);
        RequireText(options.Shares, MaximumScript, true);
    }

    /// <summary>Checks an entry and normalizes its immutable path identities.</summary>
    /// <param name="entry">The candidate registry record.</param>
    /// <returns>The validated normalized entry.</returns>
    /// <exception cref="ArgumentException">The identity, paths, reference or settings are invalid.</exception>
    internal static WorktreeEntry Entry(WorktreeEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Id == Guid.Empty)
        {
            throw new ArgumentException("A worktree requires a stable nonempty identity.", nameof(entry));
        }

        var root = PathKey(entry.Root);
        var target = PathKey(entry.Target);
        if (Paths.Equals(root, target))
        {
            throw new ArgumentException("An independent checkout must have its own target path.", nameof(entry));
        }

        Reference(entry.Branch);
        Options(entry.Options);
        return entry with { Root = root, Target = target };
    }

    /// <summary>Rejects option-like and whitespace-bearing Git names.</summary>
    /// <param name="reference">The selected base or retained branch.</param>
    /// <exception cref="ArgumentException">The value is not a bounded reference token.</exception>
    private static void Reference(string reference)
    {
        RequireText(reference, MaximumReference, false);
        if (reference.Length == 0 || reference[0] == '-')
        {
            throw new ArgumentException("Choose a nonempty Git reference without whitespace or leading options.", nameof(reference));
        }

        foreach (var character in reference)
        {
            if (char.IsWhiteSpace(character))
            {
                throw new ArgumentException("A Git reference cannot contain whitespace.", nameof(reference));
            }
        }
    }

    /// <summary>Bounds UTF-8 text and permits only ordinary multiline configuration control characters.</summary>
    /// <param name="text">The candidate value.</param>
    /// <param name="maximum">The character and byte bound.</param>
    /// <param name="multiline">Whether CR, LF and tab are permitted.</param>
    /// <exception cref="ArgumentException">The value contains invalid text or exceeds the bound.</exception>
    private static void RequireText(string text, int maximum, bool multiline)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > maximum || _utf8.GetByteCount(text) > maximum)
        {
            throw new ArgumentException("The worktree setting exceeds its storage limit.", nameof(text));
        }

        foreach (var character in text)
        {
            if (char.IsControl(character) && !(multiline && character is '\r' or '\n' or '\t'))
            {
                throw new ArgumentException("The worktree setting contains unsupported control characters.", nameof(text));
            }
        }
    }
}
