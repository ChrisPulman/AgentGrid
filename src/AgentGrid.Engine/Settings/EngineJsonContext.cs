// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using System.Text.Json.Serialization;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Updates;

namespace AgentGrid.Engine.Settings;

/// <summary>Generates the serializers for the node's files, which keeps the node free of reflection.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    WriteIndented = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(NodeSettings))]
[JsonSerializable(typeof(NodeLimits))]
[JsonSerializable(typeof(TrustedMaster[]))]
[JsonSerializable(typeof(PairingOffer))]
[JsonSerializable(typeof(Dictionary<string, GridMember[]>))]
[JsonSerializable(typeof(Dictionary<string, AccountLimit>))]
[JsonSerializable(typeof(TaskState))]
[JsonSerializable(typeof(TaskPlan))]
[JsonSerializable(typeof(UpdateJournal))]
[JsonSerializable(typeof(UpdateFailure[]))]
[JsonSerializable(typeof(Dictionary<string, Agenda>))]
[JsonSerializable(typeof(Dictionary<Guid, QueuedTask[]>))]
internal sealed partial class EngineJsonContext : JsonSerializerContext;
