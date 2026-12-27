// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;
using AgentGrid.Core.Client;

namespace AgentGrid.Node;

/// <summary>JSON metadata for ahead of time compilation.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(NodeEndpoint))]
[JsonSerializable(typeof(TaskReply))]
[JsonSerializable(typeof(TaskCatalogEntry[]))]
internal partial class TaskJsonContext : JsonSerializerContext;
