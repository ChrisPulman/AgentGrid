// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Core.Client;

/// <summary>Provides reflection-free shared-tool wire serialization.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SharedToolRequest))]
[JsonSerializable(typeof(SharedToolReply))]
internal sealed partial class SharedToolJsonContext : JsonSerializerContext;
