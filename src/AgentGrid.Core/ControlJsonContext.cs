// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Core;

/// <summary>Serializes the rare messages that configure hosts and tasks.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(Wire.TerminalRequest))]
[JsonSerializable(typeof(Wire.TerminalReply))]
[JsonSerializable(typeof(Wire.NotebookRequest))]
[JsonSerializable(typeof(Wire.NotebookReply))]
[JsonSerializable(typeof(BotCommand))]
[JsonSerializable(typeof(BotReply))]
[JsonSerializable(typeof(TaskRequest))]
[JsonSerializable(typeof(NativeChildEvent))]
[JsonSerializable(typeof(RunReply))]
[JsonSerializable(typeof(UsageSample[]))]
[JsonSerializable(typeof(TaskBudgetChange))]
[JsonSerializable(typeof(GridMember[]))]
[JsonSerializable(typeof(ProjectCommand))]
[JsonSerializable(typeof(ProjectAnswer))]
[JsonSerializable(typeof(WorkspaceMessage))]
[JsonSerializable(typeof(AgentOffer[]))]
[JsonSerializable(typeof(Agenda))]
[JsonSerializable(typeof(ScheduledTask[]))]
[JsonSerializable(typeof(TaskQueue))]
[JsonSerializable(typeof(TailnetReport))]
internal sealed partial class ControlJsonContext : JsonSerializerContext;
