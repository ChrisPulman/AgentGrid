// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace AgentGrid.App.Services.Machines;

/// <summary>Serializes lifecycle journals without reflection.</summary>
[JsonSourceGenerationOptions(RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(MachineStore.MachineJournal))]
internal sealed partial class MachineJournalJson : JsonSerializerContext;
