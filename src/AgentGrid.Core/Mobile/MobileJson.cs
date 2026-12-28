// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace AgentGrid.Core.Mobile;

/// <summary>Wire types for the phone and Master.</summary>
[JsonSourceGenerationOptions(RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(MobileEnvelope))]
[JsonSerializable(typeof(MobileReply))]
internal sealed partial class MobileJson : JsonSerializerContext;
