// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Contains a completed reply document and its accessible alternative.</summary>
/// <param name="Html">The original document.</param>
/// <param name="Fallback">The readable alternative.</param>
/// <param name="Result">The object-valued tool result, or an empty string.</param>
/// <param name="Server">The authenticated tool server, or an empty string.</param>
internal sealed record ReplyContent(string Html, string Fallback, string Result, string Server);
