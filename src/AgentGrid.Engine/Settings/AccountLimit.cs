// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Settings;

/// <summary>Remembers that the account of an agent has no usage left.</summary>
/// <param name="State">Why.</param>
/// <param name="Until">When it has usage left again or gets another try.</param>
internal readonly record struct AccountLimit(AccountState State, DateTimeOffset Until);
