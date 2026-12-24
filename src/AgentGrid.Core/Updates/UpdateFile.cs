// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Updates;

/// <summary>Describes one file of a version.</summary>
/// <param name="Platform">The operating system and processor it is for, such as linux-x64.</param>
/// <param name="Name">The name in the program folder.</param>
/// <param name="Size">The number of bytes.</param>
/// <param name="Hash">The SHA-256 hash of the content.</param>
/// <param name="IsNode">Whether the node needs it. The other files belong to the desktop application.</param>
internal sealed record UpdateFile(
    string Platform,
    string Name,
    long Size,
    string Hash,
    bool IsNode);
