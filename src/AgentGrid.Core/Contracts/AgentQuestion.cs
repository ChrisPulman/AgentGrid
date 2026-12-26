// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Is a question that an agent has for the user.</summary>
/// <param name="Title">What it is about, in a word or two, or an empty string.</param>
/// <param name="Text">The question.</param>
/// <param name="IsMultiple">Whether more than one of the suggested answers may be chosen.</param>
/// <param name="Options">The answers that the agent suggests. The user can always write another one.</param>
internal sealed record AgentQuestion(string Title, string Text, bool IsMultiple, QuestionOption[] Options);
