// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace AgentGrid.App.Plugins;

/// <summary>Supplies native compilation metadata for plugin snapshots.</summary>
[JsonSerializable(typeof(JsonObject))]
internal sealed partial class PluginJsonContext : JsonSerializerContext;
