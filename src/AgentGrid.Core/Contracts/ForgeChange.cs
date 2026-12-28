// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>One open change and the reviewed source commit.</summary>
/// <param name="Number">Change number in this repository.</param>
/// <param name="Title">Title of the change.</param>
/// <param name="Branch">Source branch.</param>
/// <param name="Target">Destination branch.</param>
/// <param name="Url">The validated address.</param>
/// <param name="Head">Source commit.</param>
/// <param name="Draft">Whether the change is still a draft.</param>
/// <param name="Fork">Whether the branch comes from another project.</param>
internal sealed record ForgeChange(int Number, string Title, string Branch, string Target, string Url, string Head, bool Draft, bool Fork);
