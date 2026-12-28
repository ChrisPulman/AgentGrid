// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Describes a source-color span without changing the document.</summary>
/// <param name="Start">The UTF-16 character offset.</param>
/// <param name="Length">The number of UTF-16 characters.</param>
/// <param name="Kind">The lexical role.</param>
internal readonly record struct CodeToken(int Start, int Length, CodeTokenKind Kind);
