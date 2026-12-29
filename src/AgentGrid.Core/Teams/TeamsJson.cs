// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace AgentGrid.Core.Teams;

/// <summary>Source-generated transport metadata for the native Master.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(TeamsDelivery))]
[JsonSerializable(typeof(TeamsOutbound))]
internal sealed partial class TeamsJson : JsonSerializerContext;
