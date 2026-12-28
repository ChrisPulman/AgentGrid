// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Security;
using Avalonia.Threading;

namespace AgentGrid.App.Services.Mcp;

/// <summary>Serializes authorization and task ownership on the Master dispatcher.</summary>
internal sealed partial class McpAccess
{
    /// <summary>Retains only public milestones, never reasoning or tool arguments.</summary>
    /// <param name="thread">Conversation.</param>
    /// <param name="item">Incoming update.</param>
    internal void Track(ThreadViewModel thread, in FeedEvent item)
    {
        if (_grants.Count == 0 || item.Lane.Lane != 0 || thread.TaskId != item.Lane.RunId)
        {
            return;
        }

        var detail = item.Kind switch
        {
            FeedKind.Phase => thread.Main.Phase.ToString(),
            FeedKind.Approval => "Waiting for the desktop owner",
            FeedKind.Resolved => "Desktop decision recorded",
            FeedKind.Activity => "Agent activity",
            _ => string.Empty,
        };
        if (detail.Length == 0)
        {
            return;
        }

        foreach (var grant in _grants.Values)
        {
            if (Array.IndexOf(grant.Tools, Events) >= 0 && CanRead(grant, thread.TaskId))
            {
                Remember(grant, thread.TaskId, item.Kind.ToString(), detail);
            }
        }
    }

    /// <summary>Checks the single shared task or an owned launch.</summary>
    /// <param name="grant">Session.</param>
    /// <param name="id">Turn.</param>
    /// <returns>Whether it may be inspected.</returns>
    private static bool CanRead(McpGrant grant, Guid id) => grant.Shared == id || grant.Owned.Contains(id);

    /// <summary>Retains the last public milestones.</summary>
    /// <param name="grant">Session.</param>
    /// <param name="id">Task.</param>
    /// <param name="kind">Category.</param>
    /// <param name="detail">Public status.</param>
    private static void Remember(McpGrant grant, Guid id, string kind, string detail)
    {
        const int maximum = 128;
        grant.Advance();
        grant.Events.Enqueue((grant.Cursor, id, kind, detail));
        if (grant.Events.Count > maximum)
        {
            _ = grant.Events.Dequeue();
        }
    }

    /// <summary>Marshals calls from the current-user pipe.</summary>
    /// <param name="secret">Presented capability.</param>
    /// <param name="tool">Requested operation.</param>
    /// <param name="json">Untrusted arguments.</param>
    /// <param name="token">Deadline.</param>
    /// <returns>Approved JSON result.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private Task<string> DispatchAsync(string secret, string tool, string json, CancellationToken token) =>
        Dispatcher.UIThread.InvokeAsync(async () => await ExecuteAsync(secret, tool, json, token));

    /// <summary>Audits denials and checks grant validity again before returning results.</summary>
    /// <param name="secret">Presented capability.</param>
    /// <param name="tool">Requested operation.</param>
    /// <param name="json">Untrusted arguments.</param>
    /// <param name="token">Request deadline.</param>
    /// <returns>Approved JSON result.</returns>
    /// <exception cref="InvalidOperationException">Request refused.</exception>
    private async Task<string> ExecuteAsync(string secret, string tool, string json, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var digest = Secrets.Hash(secret);
        var grant = FindGrant(digest);
        try
        {
            if (grant is null || !Allowed(grant, tool))
            {
                throw new InvalidOperationException("Not authorized.");
            }

            var args = McpArguments.Read(tool, json);
            var reply = await InvokeAsync(grant, tool, args, token);
            token.ThrowIfCancellationRequested();
            if (!_grants.ContainsKey(grant.Info.Id))
            {
                throw new InvalidOperationException("Revoked.");
            }

            if (tool != Capabilities)
            {
                Record(grant, $"Allowed {tool}", args.Target);
            }

            return reply;
        }
        catch (Exception error) when (error is InvalidOperationException or JsonException or IOException or ArgumentException or UnauthorizedAccessException)
        {
            Record(grant, "Denied or unavailable", default);
            throw new InvalidOperationException("Access denied or unavailable.");
        }
    }

    /// <summary>Rechecks tool authority and the live desktop selection.</summary>
    /// <param name="grant">Approved scope.</param>
    /// <param name="tool">Requested operation.</param>
    /// <returns>Whether the operation is available.</returns>
    private bool Allowed(McpGrant grant, string tool) => (tool == Capabilities || Array.IndexOf(grant.Tools, tool) >= 0) && main.McpCurrent(grant);

    /// <summary>Matches a capability against active grants only.</summary>
    /// <param name="digest">Presented hash.</param>
    /// <returns>Matching session.</returns>
    private McpGrant? FindGrant(string digest)
    {
        foreach (var grant in _grants.Values)
        {
            if (Secrets.AreEqual(digest, grant.Hash))
            {
                return grant;
            }
        }

        return null;
    }

    /// <summary>Routes a validated request within its approved scope.</summary>
    /// <param name="grant">Client permissions.</param>
    /// <param name="tool">Approved operation.</param>
    /// <param name="args">Validated arguments.</param>
    /// <param name="token">Request timeout.</param>
    /// <returns>Public result.</returns>
    /// <exception cref="InvalidOperationException">Resource is out of scope.</exception>
    private async Task<string> InvokeAsync(McpGrant grant, string tool, McpArguments args, CancellationToken token) => tool switch
    {
        Capabilities => McpOutput.Tools(grant),
        Discover => McpOutput.Project(grant),
        Events when CanRead(grant, args.Target) => McpOutput.Snapshot(grant, main.McpThread(grant, args.Target), args.After),
        Launch when grant.Project.Id == args.Target => await MutateAsync(grant, tool, args, token),
        Message when grant.Owned.Contains(args.Target) => await MutateAsync(grant, tool, args, token),
        _ => throw new InvalidOperationException("Out of scope."),
    };

    /// <summary>Reserves request identifiers before starting side effects.</summary>
    /// <param name="grant">Grant owning the request.</param>
    /// <param name="tool">Approved mutation.</param>
    /// <param name="args">Validated prompt.</param>
    /// <param name="token">Deadline.</param>
    /// <returns>Task identity.</returns>
    /// <exception cref="InvalidOperationException">Duplicate or unconfirmed request.</exception>
    private async Task<string> MutateAsync(McpGrant grant, string tool, McpArguments args, CancellationToken token)
    {
        const int maximum = 256;
        var digest = Secrets.Hash($"{tool}:{args.Target:N}:{args.Prompt}");
        if (grant.Requests.TryGetValue(args.Request, out var existing))
        {
            return Secrets.AreEqual(existing.Digest, digest) && existing.Reply.Length != 0 ? existing.Reply : throw new InvalidOperationException("Request already used.");
        }

        if (grant.Requests.Count >= maximum)
        {
            throw new InvalidOperationException("Session limit reached.");
        }

        var id = tool == Launch ? Guid.NewGuid() : args.Target;
        Record(grant, $"Requested {tool}", id);
        grant.Requests.Add(args.Request, (digest, string.Empty));
        if (tool == Launch)
        {
            await main.StartMcpAsync(grant, id, args.Prompt, token);
            _ = grant.Owned.Add(id);
            Remember(grant, id, "Launch", "Accepted");
        }
        else if (!await main.MessageMcpAsync(main.McpThread(grant, id), args.Prompt))
        {
            throw new InvalidOperationException("Message unconfirmed.");
        }

        var reply = McpOutput.Receipt(id);
        grant.Requests[args.Request] = (digest, reply);
        return reply;
    }
}
