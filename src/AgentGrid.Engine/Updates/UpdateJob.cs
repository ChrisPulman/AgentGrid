// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Updates;

namespace AgentGrid.Engine.Updates;

/// <summary>Is a version that is on its way into this host.</summary>
/// <param name="package">The version.</param>
/// <param name="files">The files to replace.</param>
internal sealed class UpdateJob(UpdatePackage package, UpdateFile[] files)
{
    /// <summary>Gets the version.</summary>
    public UpdatePackage Package => package;

    /// <summary>Gets the files to replace.</summary>
    public UpdateFile[] Files => files;

    /// <summary>Gets or sets a value indicating whether the version was tried and works.</summary>
    public bool IsChecked { get; set; }

    /// <summary>Gets or sets how often it did not work.</summary>
    public int Attempts { get; set; }

    /// <summary>Gets or sets when to try it again.</summary>
    public DateTimeOffset NotBefore { get; set; }

    /// <summary>Gets or sets what the masters and the owner want.</summary>
    public UpdateWish Wish { get; set; }
}
