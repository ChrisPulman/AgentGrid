// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Says how a file differs from the last commit.</summary>
internal enum ChangeKind
{
    /// <summary>The content changed.</summary>
    Modified = 0,

    /// <summary>The file is new.</summary>
    Added = 1,

    /// <summary>The file was deleted.</summary>
    Deleted = 2,

    /// <summary>A merge could not combine both versions.</summary>
    Conflict = 3,
}
