// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Is one answer that an agent suggests.</summary>
/// <param name="Label">The answer.</param>
/// <param name="Description">What it means, or an empty string.</param>
internal sealed record QuestionOption(string Label, string Description);
