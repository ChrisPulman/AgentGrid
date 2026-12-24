// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace AgentGrid.Core.Updates;

/// <summary>Serializes the list of files that comes with every version. Its form never changes, because older versions read it.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SignedList))]
[JsonSerializable(typeof(UpdateList))]
internal sealed partial class UpdateJsonContext : JsonSerializerContext;
