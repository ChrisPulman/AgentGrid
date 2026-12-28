// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace AgentGrid.Mobile.Client;

/// <summary>AOT serialization metadata for encrypted state.</summary>
[JsonSerializable(typeof(MobileState))]
internal sealed partial class MobileStateJson : JsonSerializerContext;
