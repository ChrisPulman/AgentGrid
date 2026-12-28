// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Contains inert source and text-only output from one parsed notebook cell.</summary>
/// <param name="Kind">The v4 cell type, code, markdown or raw.</param>
/// <param name="Source">The decoded source text without interpretation.</param>
/// <param name="Output">The bounded inert output preview.</param>
/// <param name="ExecutionCount">The recorded execution count, or null before execution.</param>
internal sealed record NotebookCell(string Kind, string Source, string Output, int? ExecutionCount);
