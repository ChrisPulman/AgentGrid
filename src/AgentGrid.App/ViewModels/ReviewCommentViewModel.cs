// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>A review note tied to displayed diff rows in one revision.</summary>
/// <param name="file">The host, folder and file identity.</param>
/// <param name="revision">The diff fingerprint.</param>
/// <param name="first">The first displayed row.</param>
/// <param name="last">The last displayed row.</param>
/// <param name="text">The feedback.</param>
/// <param name="context">The quoted rows.</param>
internal sealed class ReviewCommentViewModel(string file, string revision, int first, int last, string text, string context) : ViewModel
{
    /// <summary>Gets the host, folder and file identity.</summary>
    public string File { get; } = file;

    /// <summary>Gets the diff fingerprint.</summary>
    public string Revision { get; } = revision;

    /// <summary>Gets the file, row range and feedback without hiding the feedback below context.</summary>
    public string Summary { get; } = $"{file} · diff rows {first}-{last}\n{text}";

    /// <summary>Gets the feedback and anchor.</summary>
    public string Context { get; } = $"File {file}\nDiff revision {revision}\nDisplayed diff rows {first}-{last}\nQuoted lines\n{context}\nReviewer feedback\n{text}";

    /// <summary>Gets or sets a value indicating whether the next request includes this note.</summary>
    public bool IsSelected { get; set => Set(ref field, value); } = true;

    /// <summary>Gets or sets a value indicating whether the reviewer resolved this note.</summary>
    public bool IsResolved { get; set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the file changed since the note was written.</summary>
    public bool IsOutdated { get; internal set => Set(ref field, value); }
}
