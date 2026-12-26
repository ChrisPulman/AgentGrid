// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;

namespace AgentGrid.Core.Contracts;

/// <summary>Tells how much of one limit of an account is used.</summary>
/// <param name="Name">What the limit counts, such as a week.</param>
/// <param name="Percent">The used part, from 0 to 100.</param>
/// <param name="ResetsAt">When it starts again, in Unix seconds, or zero when that is not known.</param>
/// <param name="IsForAll">Whether the limit is for all work, and not only for one model.</param>
[StructLayout(LayoutKind.Auto)]
internal readonly record struct UsageWindow(string Name, int Percent, long ResetsAt, bool IsForAll)
{
    /// <summary>The percent of a limit that is used up.</summary>
    internal const int Full = 100;
}
