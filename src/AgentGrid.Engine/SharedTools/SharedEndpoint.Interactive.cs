// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;

namespace AgentGrid.Engine.SharedTools;

/// <summary>Restricts interactive invocations to a single granted tool call.</summary>
internal static partial class SharedEndpoint
{
    /// <summary>JSON-RPC method property.</summary>
    private const string MethodProperty = "method";

    /// <summary>JSON-RPC parameters property.</summary>
    private const string ParametersProperty = "params";

    /// <summary>JSON-RPC correlation property.</summary>
    private const string IdentifierProperty = "id";

    /// <summary>Validates, initializes and forwards exactly one tool invocation.</summary>
    /// <param name="url">Owner configured endpoint.</param>
    /// <param name="credential">Node-local credential.</param>
    /// <param name="tools">Previously granted tool names.</param>
    /// <param name="json">Reviewed request.</param>
    /// <param name="active">Fresh authorization predicate.</param>
    /// <param name="token">Invocation lifetime.</param>
    /// <returns>The full bounded response.</returns>
    /// <exception cref="InvalidOperationException">The request or response is unsafe.</exception>
    internal static async Task<string> CallInteractiveAsync(string url, string credential, string[] tools, string json, Func<Task<bool>> active, CancellationToken token)
    {
        if (Encoding.UTF8.GetByteCount(json) > BodyLimit)
        {
            throw new InvalidOperationException("Tool request exceeds the size limit.");
        }

        using var document = Parse(json);
        var root = document.RootElement;
        if (!UniqueProperties(root) || !InteractiveEnvelope(root, tools))
        {
            throw new InvalidOperationException("Invalid tool invocation.");
        }

        var endpoint = Validate(url);
        if (!await active().ConfigureAwait(false))
        {
            return Failure(root);
        }

        using var initialized = Parse(await SendAsync(endpoint, credential, Initialize, token).ConfigureAwait(false));
        ValidateInitialization(initialized.RootElement);
        if (!await active().ConfigureAwait(false))
        {
            return Failure(root);
        }

        _ = await SendAsync(endpoint, credential, Initialized, token).ConfigureAwait(false);
        if (!await active().ConfigureAwait(false))
        {
            return Failure(root);
        }

        var response = await SendAsync(endpoint, credential, json, token).ConfigureAwait(false);
        using var responseDocument = Parse(response);
        return await active().ConfigureAwait(false) && InteractiveResponse(responseDocument.RootElement, root)
            ? response
            : Failure(root);
    }

    /// <summary>Rejects duplicate keys throughout untrusted JSON.</summary>
    /// <param name="value">JSON value.</param>
    /// <returns>Whether every object has unique property names.</returns>
    internal static bool UniqueProperties(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name) || !UniqueProperties(property.Value))
                {
                    return false;
                }
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                if (!UniqueProperties(item))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Checks a correlated response without protocol notifications.</summary>
    /// <param name="reply">Upstream response.</param>
    /// <param name="request">Reviewed request.</param>
    /// <returns>Whether the response is safe to return.</returns>
    private static bool InteractiveResponse(JsonElement reply, JsonElement request) =>
        UniqueProperties(reply) && IsEnvelope(reply)
        && reply.TryGetProperty(IdentifierProperty, out var responseId) && responseId.GetRawText() == request.GetProperty(IdentifierProperty).GetRawText()
        && !reply.TryGetProperty(MethodProperty, out _) && !reply.TryGetProperty(ParametersProperty, out _)
        && reply.TryGetProperty("result", out _) != reply.TryGetProperty("error", out _);

    /// <summary>Checks the exact tools/call envelope and object arguments.</summary>
    /// <param name="root">Request envelope.</param>
    /// <param name="tools">Granted tool names.</param>
    /// <returns>Whether the invocation stays within its grant.</returns>
    private static bool InteractiveEnvelope(JsonElement root, string[] tools)
    {
        if (!IsEnvelope(root) || !OnlyProperties(root, ["jsonrpc", IdentifierProperty, MethodProperty, ParametersProperty])
            || !root.TryGetProperty(MethodProperty, out var operation) || operation.ValueKind != JsonValueKind.String || operation.GetString() != "tools/call"
            || !InteractiveIdentifier(root) || !root.TryGetProperty(ParametersProperty, out var parameters))
        {
            return false;
        }

        return InteractiveParameters(parameters, tools);
    }

    /// <summary>Requires a string or integer request correlation value.</summary>
    /// <param name="root">Request envelope.</param>
    /// <returns>Whether the correlation value is supported.</returns>
    private static bool InteractiveIdentifier(JsonElement root) =>
        root.TryGetProperty(IdentifierProperty, out var requestId)
        && (requestId.ValueKind == JsonValueKind.String || (requestId.ValueKind == JsonValueKind.Number && requestId.TryGetInt64(out _)));

    /// <summary>Requires granted tool names and object arguments without extra fields.</summary>
    /// <param name="parameters">Tool parameters.</param>
    /// <param name="tools">Granted tool names.</param>
    /// <returns>Whether the parameters are within the grant.</returns>
    private static bool InteractiveParameters(JsonElement parameters, string[] tools) =>
        parameters.ValueKind == JsonValueKind.Object && OnlyProperties(parameters, ["name", "arguments"])
        && parameters.TryGetProperty("name", out var toolName) && toolName.ValueKind == JsonValueKind.String
        && Array.IndexOf(tools, toolName.GetString()) >= 0
        && (!parameters.TryGetProperty("arguments", out var arguments) || arguments.ValueKind == JsonValueKind.Object);

    /// <summary>Rejects unreviewed protocol fields.</summary>
    /// <param name="value">Object to inspect.</param>
    /// <param name="allowed">Exact property allowlist.</param>
    /// <returns>Whether every property is allowed.</returns>
    private static bool OnlyProperties(JsonElement value, string[] allowed)
    {
        foreach (var property in value.EnumerateObject())
        {
            if (Array.IndexOf(allowed, property.Name) < 0)
            {
                return false;
            }
        }

        return true;
    }
}
