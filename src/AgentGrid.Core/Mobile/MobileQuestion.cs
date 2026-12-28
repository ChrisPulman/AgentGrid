// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Mobile;

/// <summary>Describes one question in the current request.</summary>
/// <param name="Title">Display title.</param>
/// <param name="Text">Body of the message.</param>
/// <param name="Permission">Whether the question asks for permission.</param>
/// <param name="Options">Available choices.</param>
internal sealed record MobileQuestion(string Title, string Text, bool Permission, string[] Options);
