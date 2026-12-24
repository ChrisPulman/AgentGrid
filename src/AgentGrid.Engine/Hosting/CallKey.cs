// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Hosting;

/// <summary>Names a call, also when it is asked again over another connection.</summary>
/// <param name="PeerHash">Who calls.</param>
/// <param name="LinkId">What stays the same when the caller connects again.</param>
/// <param name="Number">The caller's number of the call.</param>
internal readonly record struct CallKey(string PeerHash, Guid LinkId, uint Number);
