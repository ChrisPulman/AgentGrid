// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace AgentGrid.App.Services.Machines;

/// <summary>Provides source-generated metadata for the external command protocol.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, RespectNullableAnnotations = true, AllowDuplicateProperties = false)]
[JsonSerializable(typeof(MachineProviderRequest))]
[JsonSerializable(typeof(MachineProviderReply))]
internal sealed partial class MachineProviderJson : JsonSerializerContext;
