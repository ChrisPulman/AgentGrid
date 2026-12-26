// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a changed file of a project.</summary>
/// <param name="file">The file.</param>
/// <param name="isChosen">Whether the next commit contains it.</param>
internal sealed class ChangeViewModel(ChangedFile file, bool isChosen) : ViewModel
{
    /// <summary>Gets the path inside the project.</summary>
    public string Path => file.Path;

    /// <summary>Gets the name of the file.</summary>
    public string Name { get; } = System.IO.Path.GetFileName(file.Path);

    /// <summary>Gets the folder of the file.</summary>
    public string Folder { get; } = System.IO.Path.GetDirectoryName(file.Path) ?? string.Empty;

    /// <summary>Gets the kind of change.</summary>
    public ChangeKind Kind => file.Kind;

    /// <summary>Gets the kind of change in one word.</summary>
    public string KindText => file.Kind switch
    {
        ChangeKind.Added => "new",
        ChangeKind.Deleted => "deleted",
        ChangeKind.Conflict => "conflict",
        _ => "changed",
    };

    /// <summary>Gets the color of the change.</summary>
    public Tone Tone => file.Kind switch
    {
        ChangeKind.Added => Tone.Good,
        ChangeKind.Deleted => Tone.Bad,
        ChangeKind.Conflict => Tone.Warning,
        _ => Tone.Busy,
    };

    /// <summary>Gets a value indicating whether a merge could not combine both versions.</summary>
    public bool HasConflict => file.Kind == ChangeKind.Conflict;

    /// <summary>Gets or sets a value indicating whether the next commit contains the file.</summary>
    public bool IsChosen
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => Set(ref field, value);
    } = isChosen;

    /// <summary>Describes it for a screen reader, which reads the items of a list this way.</summary>
    /// <returns>The words to read.</returns>
    public override string ToString() => $"{Path}, {KindText}";
}
