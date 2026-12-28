// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Contains a bounded interactive tool reply and its accessible fallback.</summary>
/// <param name="Html">The untrusted application document.</param>
/// <param name="Fallback">The accessible plain text result.</param>
/// <param name="Result">The JSON tool result without embedded HTML resources.</param>
/// <param name="Server">The registered shared server name.</param>
internal sealed record RunReply(string Html, string Fallback, string Result, string Server);
