// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>One check or discussion returned by a forge.</summary>
/// <param name="Name">Name of the job or thread.</param>
/// <param name="State">Reported status.</param>
/// <param name="Detail">Bounded review evidence.</param>
/// <param name="Url">The validated address.</param>
/// <param name="Failed">Whether the finding needs attention.</param>
/// <param name="Thread">Whether this is a review conversation.</param>
internal sealed record ForgeSignal(string Name, string State, string Detail, string Url, bool Failed, bool Thread);
