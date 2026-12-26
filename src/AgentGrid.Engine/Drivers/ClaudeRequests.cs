// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AgentGrid.Engine.Drivers;

/// <summary>Writes the questions about Claude Code itself. None of them sends a prompt.</summary>
internal static class ClaudeRequests
{
    /// <summary>The identifier of the first request.</summary>
    internal const string InitializeId = "agentgrid-init";

    /// <summary>The identifier of the question for the settings in use.</summary>
    internal const string SettingsId = "agentgrid-settings";

    /// <summary>The identifier of the question about the usage.</summary>
    internal const string UsageId = "agentgrid-usage";

    /// <summary>The identifier of the choice of a model.</summary>
    private const string ModelId = "agentgrid-model";

    /// <summary>Opens the control channel. Instructions travel here rather than on the command line.</summary>
    /// <param name="process">The agent.</param>
    /// <param name="instructions">The extra instructions.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the request is sent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task InitializeAsync(AgentProcess process, string instructions, CancellationToken cancellationToken) => SendAsync(
        process,
        InitializeId,
        "initialize",
        instructions,
        static (writer, extra) =>
        {
            if (extra.Length > 0)
            {
                writer.WriteString("appendSystemPrompt", extra);
            }
        },
        cancellationToken);

    /// <summary>Asks for the settings in use.</summary>
    /// <param name="process">The agent.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the request is sent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task AskSettingsAsync(AgentProcess process, CancellationToken cancellationToken) =>
        SendAsync(process, SettingsId, "get_settings", string.Empty, static (_, _) => { }, cancellationToken);

    /// <summary>Asks how much of the limits of the account is used. It costs no usage. Without the flag, Claude also goes through the saved conversations to give advice.</summary>
    /// <param name="process">The agent.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>A task that ends when the question is sent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task AskUsageAsync(AgentProcess process, CancellationToken cancellationToken) => SendAsync(
        process,
        UsageId,
        "get_usage",
        string.Empty,
        static (writer, _) => writer.WriteBoolean("skip_behaviors", true),
        cancellationToken);

    /// <summary>Chooses a model for this process only. The other request that does this sends a prompt to the model, which costs usage.</summary>
    /// <param name="process">The agent.</param>
    /// <param name="model">The model.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the request is sent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task ChooseModelAsync(AgentProcess process, string model, CancellationToken cancellationToken) => SendAsync(
        process,
        ModelId,
        "apply_flag_settings",
        model,
        static (writer, id) =>
        {
            writer.WriteStartObject("settings");
            writer.WriteString("model", id);
            writer.WriteEndObject();
        },
        cancellationToken);

    /// <summary>Sends a request.</summary>
    /// <param name="process">The agent.</param>
    /// <param name="id">The identifier.</param>
    /// <param name="subtype">The kind of request.</param>
    /// <param name="value">What the request is about.</param>
    /// <param name="write">Writes that.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the request is sent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task SendAsync(AgentProcess process, string id, string subtype, string value, Action<Utf8JsonWriter, string> write, CancellationToken cancellationToken) => process.WriteAsync(
        (id, subtype, value, write),
        static (writer, state) =>
        {
            writer.WriteString(JsonNames.Type, "control_request");
            writer.WriteString(JsonNames.RequestId, state.id);
            writer.WriteStartObject(JsonNames.Request);
            writer.WriteString(JsonNames.Subtype, state.subtype);
            state.write(writer, state.value);
            writer.WriteEndObject();
        },
        cancellationToken);
}
