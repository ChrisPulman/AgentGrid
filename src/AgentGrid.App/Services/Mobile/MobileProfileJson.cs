// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace AgentGrid.App.Services.Mobile;

/// <summary>Source-generated private storage metadata.</summary>
[JsonSerializable(typeof(MobileProfile))]
internal sealed partial class MobileProfileJson : JsonSerializerContext;
