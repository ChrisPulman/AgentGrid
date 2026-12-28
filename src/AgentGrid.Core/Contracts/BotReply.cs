// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Bot state visible to an authenticated caller.</summary>
/// <param name="Caller">Public fingerprint for allow lists.</param>
/// <param name="Cards">Accessible identities.</param>
/// <param name="Message">Operation result.</param>
internal sealed record BotReply(string Caller, BotCard[] Cards, string Message);
