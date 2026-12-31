// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Mobile;

/// <summary>Describes optional controls for this pairing. The Master authorizes each request independently.</summary>
/// <param name="MayReview">Read changed files.</param>
/// <param name="MayAnswer">Respond to questions and approvals.</param>
/// <param name="MayQueue">Steer tasks and queue follow-ups.</param>
/// <param name="Alerts">Register for notifications.</param>
internal sealed record MobileGrants(bool MayReview, bool MayAnswer, bool MayQueue, bool Alerts);
