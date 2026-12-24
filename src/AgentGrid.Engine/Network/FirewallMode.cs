// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Network;

/// <summary>Says how Windows Firewall is set up now.</summary>
/// <param name="Current">The kinds of the networks this computer is in.</param>
/// <param name="Guarded">Those of them in which the firewall is on.</param>
/// <param name="Shut">Those of them in which every call is blocked, whatever the rules say.</param>
/// <param name="IsManaged">Whether a company decides, so that the rules of this computer do not count.</param>
internal readonly record struct FirewallMode(FirewallNetworks Current, FirewallNetworks Guarded, FirewallNetworks Shut, bool IsManaged);
