// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>A proposed publication bound to both branch tips.</summary>
/// <param name="Branch">Source branch.</param>
/// <param name="Head">Source commit.</param>
/// <param name="Target">Destination branch.</param>
/// <param name="Base">Reviewed destination commit.</param>
/// <param name="Title">Title of the change.</param>
/// <param name="Body">Editable description.</param>
internal sealed record ForgeDraft(string Branch, string Head, string Target, string Base, string Title, string Body);
