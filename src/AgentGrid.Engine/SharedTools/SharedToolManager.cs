// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Previews;

namespace AgentGrid.Engine.SharedTools;

/// <summary>Checks owner consent and tests each candidate before publishing it.</summary>
/// <param name="node">Existing node profile.</param>
internal sealed class SharedToolManager(string node)
{
    /// <summary>Explicit permissions independent of other host features.</summary>
    internal static readonly HostConsent Consent = new("shared-tool-consents");

    /// <summary>Limit on environment reference lengths.</summary>
    private const int MaximumName = 128;

    /// <summary>Resolves an owner-configured bearer token bound to this exact endpoint.</summary>
    /// <param name="item">Reviewed definition.</param>
    /// <returns>The local bearer token, or empty for an anonymous server.</returns>
    /// <exception cref="InvalidOperationException">The reference is unavailable or mismatched.</exception>
    internal static string Resolve(SharedTool item)
    {
        var name = item.Credential;
        if (name.Length == 0)
        {
            return string.Empty;
        }

        if (name.Length > MaximumName || !name.StartsWith("AGENTGRID_MCP_", StringComparison.Ordinal)
            || name is "AGENTGRID_MCP_PIPE" or "AGENTGRID_MCP_TOKEN" || name.EndsWith("_URL", StringComparison.Ordinal)
            || Environment.GetEnvironmentVariable($"{name}_URL") != item.Url
            || Environment.GetEnvironmentVariable(name) is not { Length: > 0 } secret)
        {
            throw new InvalidOperationException("The shared server credential is missing or belongs to a different endpoint.");
        }

        return secret;
    }

    /// <summary>Applies one revision-checked operation.</summary>
    /// <param name="owner">Authenticated Master hash.</param>
    /// <param name="request">Project operation.</param>
    /// <param name="token">Connection lifetime.</param>
    /// <returns>The redacted result.</returns>
    internal async Task<SharedToolReply> ExecuteAsync(string owner, SharedToolRequest request, CancellationToken token)
    {
        if (!Consent.Allows(node, owner))
        {
            return new(false, "Run agentgrid-node shared-tools allow on the host. Include the paired Master name for a remote connection.", []);
        }

        if (request.Project == Guid.Empty || request.Item is not { Name: not null, Url: not null, Credential: not null, Skill: not null, Version: not null })
        {
            return new(false, "Select a saved project and a valid item.", []);
        }

        try
        {
            return await ManageAsync(owner, request, token).ConfigureAwait(false);
        }
        catch (Exception error) when (Handled(error))
        {
            return new(false, "Check the endpoint, credential binding and unique names. Refresh before retrying a changed revision.", []);
        }
    }

    /// <summary>Checks expected validation and transport errors.</summary>
    /// <param name="error">Failure to classify.</param>
    /// <returns>Whether an operation can report a redacted failure.</returns>
    private static bool Handled(Exception error) =>
        error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException
            or HttpRequestException or System.Text.Json.JsonException or FormatException or KeyNotFoundException or OperationCanceledException;

    /// <summary>Tests a stateless server or validates reviewed skill instructions.</summary>
    /// <param name="item">Untrusted candidate.</param>
    /// <param name="token">Request lifetime.</param>
    /// <returns>Candidate with host-discovered tool names.</returns>
    private static async Task<SharedTool> TestAsync(SharedTool item, CancellationToken token)
    {
        var candidate = item with { Revision = Guid.NewGuid(), Tools = [] };
        SharedToolStore.Validate(candidate);
        if (candidate.Url.Length > 0)
        {
            var discovered = await SharedEndpoint.ProbeAsync(candidate.Url, Resolve(candidate), token).ConfigureAwait(false);
            candidate = candidate with { Tools = discovered };
            SharedToolStore.Validate(candidate);
        }

        return candidate;
    }

    /// <summary>Runs a validated operation with a fresh authorization check after network access.</summary>
    /// <param name="owner">Authenticated Master.</param>
    /// <param name="request">Selected project and operation.</param>
    /// <param name="token">Session lifetime.</param>
    /// <returns>Current inventory or a preview.</returns>
    private async Task<SharedToolReply> ManageAsync(string owner, SharedToolRequest request, CancellationToken token)
    {
        var store = new SharedToolStore(node);
        var item = request.Item;
        if (request.Operation is "test" or "install" or "update")
        {
            item = await TestAsync(item, token).ConfigureAwait(false);
        }

        token.ThrowIfCancellationRequested();
        if (!Consent.Allows(node, owner))
        {
            return new(false, "The host revoked access.", []);
        }

        if (request.Operation == "test")
        {
            return new(true, "Test passed. No project settings changed.", [item]);
        }

        if (request.Operation != "list")
        {
            store.Apply(request.Project, owner, request.Operation, item, request.Expected);
        }

        return new(true, "Project tools loaded. Changes apply to new runs on this host.", store.List(request.Project, owner));
    }
}
