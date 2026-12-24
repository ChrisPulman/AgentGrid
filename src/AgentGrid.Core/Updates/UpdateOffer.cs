// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Updates;

/// <summary>Offers a version to a host.</summary>
/// <param name="Wish">What the sender wants beyond that.</param>
/// <param name="Package">The signed list of files. It is empty when the version that the host knows already is meant.</param>
internal sealed record UpdateOffer(UpdateWish Wish, byte[] Package);
