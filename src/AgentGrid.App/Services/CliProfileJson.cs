// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;
using AgentGrid.Core.Wire;

namespace AgentGrid.App.Services;

/// <summary>Serializes reviewed CLI profiles without reflection.</summary>
[JsonSourceGenerationOptions(
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(CliProfile[]))]
internal sealed partial class CliProfileJson : JsonSerializerContext;
