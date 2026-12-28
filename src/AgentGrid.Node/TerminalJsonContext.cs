// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;
using AgentGrid.Core.Client;
using AgentGrid.Core.Wire;

namespace AgentGrid.Node;

/// <summary>Reads dedicated terminal profiles and writes terminal replies without reflection.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(NodeEndpoint))]
[JsonSerializable(typeof(TerminalReply))]
internal sealed partial class TerminalJsonContext : JsonSerializerContext;
