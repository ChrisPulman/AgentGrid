// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Settings;

/// <summary>Records a master that may use the node.</summary>
/// <param name="Name">The master's display name.</param>
/// <param name="TokenHash">The hash of its token.</param>
/// <param name="PairedAt">When it was paired.</param>
internal sealed record TrustedMaster(string Name, string TokenHash, DateTimeOffset PairedAt);
