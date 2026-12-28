// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Engine.Managed;

namespace AgentGrid.Engine.SharedTools;

/// <summary>Serves a single paired and owner-approved interactive tool invocation.</summary>
internal static class ReplyToolWire
{
    /// <summary>Safe failure envelope without upstream information.</summary>
    private const string Denied = """{"jsonrpc":"2.0","id":null,"error":{"code":-32600,"message":"Shared capability unavailable."}}""";

    /// <summary>Maximum request JSON depth.</summary>
    private const int MaximumDepth = 16;

    /// <summary>Reads, authorizes and executes one bounded invocation.</summary>
    /// <param name="node">Node profile.</param>
    /// <param name="hash">Authenticated Master identity.</param>
    /// <param name="stream">Dedicated paired stream.</param>
    /// <param name="ending">Connection lifetime.</param>
    /// <returns>Completion of the exchange.</returns>
    internal static async Task RunAsync(string node, string hash, Stream stream, CancellationTokenSource ending)
    {
        ending.CancelAfter(ReplyToolClient.Deadline);
        var token = ending.Token;
        var response = Denied;
        try
        {
            var json = await McpPipeFrame.ReadAsync(stream, ReplyToolClient.MaximumBytes, token).ConfigureAwait(false);
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaximumDepth });
            var request = SharedEndpoint.UniqueProperties(document.RootElement)
                ? JsonSerializer.Deserialize(json, ReplyToolJsonContext.Default.ReplyToolRequest)
                : null;
            if (ValidRequest(request) && SharedToolManager.Consent.Allows(node, hash))
            {
                response = await ExecuteAsync(node, hash, request!, token).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException or UnauthorizedAccessException
            or HttpRequestException or NotSupportedException || McpPipeFrame.IsTransport(error))
        {
            response = Denied;
        }

        await McpPipeFrame.WriteAsync(stream, response, ReplyToolClient.MaximumBytes, token).ConfigureAwait(false);
    }

    /// <summary>Requires the complete saved project invocation scope.</summary>
    /// <param name="request">Decoded request.</param>
    /// <returns>Whether required scope fields are present.</returns>
    private static bool ValidRequest(ReplyToolRequest? request) =>
        request is { Project: var project, Folder: not null, Server: not null, Request: not null } && project != Guid.Empty;

    /// <summary>Resolves only existing owner-scoped server configuration.</summary>
    /// <param name="node">Node profile.</param>
    /// <param name="hash">Paired owner.</param>
    /// <param name="request">Reviewed invocation.</param>
    /// <param name="token">Request lifetime.</param>
    /// <returns>The complete safe response.</returns>
    private static async Task<string> ExecuteAsync(string node, string hash, ReplyToolRequest request, CancellationToken token)
    {
        var store = new SharedToolStore(node);
        var item = Array.Find(store.List(request.Project, hash), value => value.Name == request.Server);
        if (item is null || item.Url.Length == 0)
        {
            return Denied;
        }

        async Task<bool> ActiveAsync()
        {
            if (!SharedToolManager.Consent.Allows(node, hash) || !store.Active(request.Project, hash, item.Name, item.Revision))
            {
                return false;
            }

            var report = await new ManagedPolicy(node).InspectAsync(request.Project, request.Folder, token).ConfigureAwait(false);
            return report.Success && Array.Exists(report.Settings, static setting => setting.Name == ManagedRules.Tools && setting.Value == bool.TrueString)
                && SharedToolManager.Consent.Allows(node, hash) && store.Active(request.Project, hash, item.Name, item.Revision);
        }

        return await SharedEndpoint.CallInteractiveAsync(item.Url, SharedToolManager.Resolve(item), item.Tools, request.Request, ActiveAsync, token).ConfigureAwait(false);
    }
}
