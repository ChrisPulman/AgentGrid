// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services.Automation;

/// <summary>Applies route filters and records accepted signed payloads before acknowledging them.</summary>
internal sealed partial class AutomationCoordinator
{
    /// <summary>Processes a delivery on the dispatcher.</summary>
    /// <param name="request">Raw GitHub envelope.</param>
    /// <returns>The HTTP response code.</returns>
    internal int Receive(HookRequest request)
    {
        var route = Array.Find(Routes, item => item.Id == request.RouteId);
        if (Stopped || route is not { Enabled: true } || route.Rule.Trigger == Schedule)
        {
            return (int)HttpStatusCode.NotFound;
        }

        try
        {
            var data = HookValidator.Read(request, route.Rule.Secret);
            var external = Guid.Parse(request.Delivery);
            if (!string.Equals(data.Repository, route.Rule.Repository, StringComparison.OrdinalIgnoreCase))
            {
                return (int)HttpStatusCode.Forbidden;
            }

            return Array.Exists(Deliveries, item => item.RouteId == route.Id && (item.ExternalId == external || Secrets.AreEqual(item.Digest, data.Digest)))
                ? (int)HttpStatusCode.Conflict
                : (int)Accept(route, request.Event, external, data);
        }
        catch (UnauthorizedAccessException)
        {
            return (int)HttpStatusCode.Unauthorized;
        }
        catch (InvalidDataException)
        {
            return (int)HttpStatusCode.BadRequest;
        }
        catch (IOException)
        {
            return (int)HttpStatusCode.ServiceUnavailable;
        }
    }

    /// <summary>Supersedes older queued work for a changed pull request.</summary>
    /// <param name="item">Saved occurrence.</param>
    /// <param name="entry">New head.</param>
    /// <returns>Reconciled occurrence.</returns>
    private static AutomationDelivery Supersede(AutomationDelivery item, AutomationDelivery entry) =>
        entry.Commit.Length > 0 && item.RouteId == entry.RouteId && item.Number == entry.Number && item.Commit != entry.Commit
            && item.Status is Pending or Waiting or Blocked or Failed or CheckFailed
            ? item with { Status = Expired }
            : item;

    /// <summary>Applies signed event filters without importing arbitrary issue text.</summary>
    /// <param name="route">Destination.</param>
    /// <param name="kind">Verified event shape.</param>
    /// <param name="external">Delivery ID.</param>
    /// <param name="data">Signed fields.</param>
    /// <returns>Acceptance status.</returns>
    private HttpStatusCode Accept(AutomationRoute route, string kind, Guid external, HookData data)
    {
        var rule = route.Rule;
        if (kind == CheckRun)
        {
            return CheckResult(route, external, data);
        }

        if (kind != rule.Trigger || data.Action != rule.Action)
        {
            return HttpStatusCode.Forbidden;
        }

        var source = $"{rule.Repository} {kind} #{data.Number} {rule.Action}";
        if (kind == Pull)
        {
            source += $" at {data.Commit}";
        }

        var state = rule.Check.Length == 0 ? Pending : Waiting;
        var entry = Hook(route.Id, external, data, state, source);
        var history = Array.ConvertAll(Deliveries, item => Supersede(item, entry));
        Save(Routes, [.. history, entry]);
        return HttpStatusCode.Accepted;
    }

    /// <summary>Releases only pull requests waiting on the named check for the exact head.</summary>
    /// <param name="route">Destination.</param>
    /// <param name="external">Delivery ID.</param>
    /// <param name="data">Signed result.</param>
    /// <returns>Acceptance status.</returns>
    private HttpStatusCode CheckResult(AutomationRoute route, Guid external, HookData data)
    {
        if (route.Rule.Trigger != Pull || route.Rule.Check.Length == 0 || route.Rule.Check != data.Check)
        {
            return HttpStatusCode.Forbidden;
        }

        var source = $"{data.Check} · {data.Conclusion} · {data.Commit}";
        var entry = Hook(route.Id, external, data, "Check received", source);
        var status = data.Conclusion == "success" ? Pending : CheckFailed;
        var history = Array.ConvertAll(Deliveries, item =>
            item.RouteId == route.Id && item.Commit == data.Commit && item.Status is Waiting or CheckFailed or Pending
                ? item with { Status = status, Detail = source }
                : item);
        Save(Routes, [.. history, entry]);
        return HttpStatusCode.Accepted;
    }

    /// <summary>Records the signed identity and source summary.</summary>
    /// <param name="route">Recipient.</param>
    /// <param name="external">GitHub delivery ID.</param>
    /// <param name="data">Validated metadata.</param>
    /// <param name="status">Initial state.</param>
    /// <param name="source">Summary.</param>
    /// <returns>The new entry.</returns>
    private AutomationDelivery Hook(Guid route, Guid external, HookData data, string status, string source) =>
        new(Guid.NewGuid(), route, clock.GetUtcNow(), status, source, Guid.Empty)
        { ExternalId = external, Digest = data.Digest, Commit = data.Commit, Number = data.Number, Source = source };
}
