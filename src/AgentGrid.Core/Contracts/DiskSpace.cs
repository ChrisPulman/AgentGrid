// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes the drive with the least room among those that agents write to.</summary>
/// <param name="Total">Its size in bytes, or zero when the host does not say.</param>
/// <param name="Free">The bytes that are free.</param>
/// <param name="State">What that means for agents.</param>
internal readonly record struct DiskSpace(long Total, long Free, DiskState State);
