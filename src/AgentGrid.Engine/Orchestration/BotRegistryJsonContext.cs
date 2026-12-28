// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Generates the private bot registry serializer.</summary>
[JsonSerializable(typeof(BotRegistryEntry[]))]
internal sealed partial class BotRegistryJsonContext : JsonSerializerContext;
