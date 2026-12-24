// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes a file that differs from the last commit.</summary>
/// <param name="Path">The path inside the repository.</param>
/// <param name="Kind">How it differs.</param>
internal sealed record ChangedFile(string Path, ChangeKind Kind);
