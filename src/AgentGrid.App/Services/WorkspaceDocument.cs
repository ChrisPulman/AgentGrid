// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Retains an opened text document and an immutable, path-bound byte snapshot.</summary>
internal sealed class WorkspaceDocument
{
    /// <summary>The selected canonical project root.</summary>
    private readonly string _root;

    /// <summary>The canonical relative file name.</summary>
    private readonly string _relative;

    /// <summary>The complete original bytes, including the encoding preamble.</summary>
    private readonly byte[] _content;

    /// <summary>Initializes a new instance of the <see cref="WorkspaceDocument"/> class.</summary>
    /// <param name="root">The validated canonical project root.</param>
    /// <param name="relative">The validated relative file name.</param>
    /// <param name="content">The original bytes.</param>
    /// <param name="text">The decoded editor text.</param>
    /// <param name="encoding">The detected encoding label.</param>
    /// <param name="endings">The detected line-ending label.</param>
    internal WorkspaceDocument(string root, string relative, byte[] content, string text, string encoding, string endings)
    {
        _root = root;
        _relative = relative;
        _content = (byte[])content.Clone();
        Text = text;
        Encoding = encoding;
        Endings = endings;
    }

    /// <summary>Gets the decoded text with every original line terminator retained.</summary>
    public string Text { get; }

    /// <summary>Gets the detected UTF encoding, including byte order and preamble choice.</summary>
    public string Encoding { get; }

    /// <summary>Gets LF, CRLF, CR, Mixed or None.</summary>
    public string Endings { get; }

    /// <summary>Moves only the snapshot binding after an independently authorized file rename.</summary>
    /// <param name="relative">The renamed project-relative file path.</param>
    /// <returns>The same document content bound to the renamed relative path.</returns>
    /// <exception cref="IOException">The target is absolute or leaves the selected project.</exception>
    internal WorkspaceDocument Relocate(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(':', StringComparison.Ordinal))
        {
            throw new IOException("Relocate the document using a project-relative file path.");
        }

        var normalized = OperatingSystem.IsWindows() ? relative.Replace('\\', '/') : relative;
        foreach (var part in normalized.Split('/'))
        {
            if (!ValidPart(part))
            {
                throw new IOException("The relocated document path must remain inside its project.");
            }
        }

        return new(_root, normalized, _content, Text, Encoding, Endings);
    }

    /// <summary>Checks both file identity within the chosen project and exact original bytes.</summary>
    /// <param name="root">The validated selected project root.</param>
    /// <param name="relative">The normalized relative target.</param>
    /// <param name="content">The bytes currently on disk.</param>
    /// <returns>Whether this is the opened version of the same document.</returns>
    internal bool Matches(string root, string relative, byte[] content)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(_root, root, comparison) && string.Equals(_relative, relative, comparison) && _content.AsSpan().SequenceEqual(content);
    }

    /// <summary>Checks a normalized rename component without touching the filesystem.</summary>
    /// <param name="part">The relative component.</param>
    /// <returns>Whether the name remains portable and unambiguous.</returns>
    private static bool ValidPart(string part) => part.Length > 0 && part is not ("." or "..") && !part.Contains('\\', StringComparison.Ordinal)
        && !part.EndsWith('.') && !part.EndsWith(' ') && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
}
