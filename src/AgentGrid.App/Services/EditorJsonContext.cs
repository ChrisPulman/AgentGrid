// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace AgentGrid.App.Services;

/// <summary>Serializes the editor protocol without reflection.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(EditorContext))]
[JsonSerializable(typeof(EditorCatalog))]
[JsonSerializable(typeof(EditorProgress))]
[JsonSerializable(typeof(EditorReply))]
internal sealed partial class EditorJsonContext : JsonSerializerContext;
