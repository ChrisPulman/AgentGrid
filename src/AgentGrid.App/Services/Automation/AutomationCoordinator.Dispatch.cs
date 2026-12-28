// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services.Automation;

/// <summary>Schedules one active task per route and records every dispatch before sending.</summary>
internal sealed partial class AutomationCoordinator
{
    /// <summary>Advances all routes on the dispatcher, coalescing overlapping timer callbacks.</summary>
    /// <returns>The asynchronous prechecks.</returns>
    internal async Task TickAsync()
    {
        if (_busy || Stopped)
        {
            return;
        }

        _busy = true;
        try
        {
            foreach (var saved in Routes)
            {
                var route = Find(saved.Id);
                if (Stopped)
                {
                    return;
                }

                ScheduleDue(route);
                var active = Array.Find(Deliveries, item => item.RouteId == route.Id && item.Status == Running);
                if (active is not null)
                {
                    Observe(route, active);
                }
                else if (route.Enabled && Array.Find(Deliveries, item => item.RouteId == route.Id && item.Status == Pending) is { } next)
                {
                    await DispatchAsync(route, next);
                }
            }
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Coalesces missed instants and skips overlapping scheduled work.</summary>
    /// <param name="route">Current trigger.</param>
    private void ScheduleDue(AutomationRoute route)
    {
        var now = clock.GetUtcNow();
        if (!route.Enabled || route.Rule.Trigger != Schedule || route.Due > now)
        {
            return;
        }

        var overlaps = Array.Exists(Deliveries, item => item.RouteId == route.Id && item.Status is Running or Pending);
        var source = $"Scheduled for {route.Due:u}";
        var entry = new AutomationDelivery(Guid.NewGuid(), route.Id, now, overlaps ? Skipped : Pending, overlaps ? "Previous delivery still active." : source, Guid.Empty) { Source = source };
        Save(Replace(route with { Due = Next(route.Rule) }), [.. Deliveries, entry]);
    }

    /// <summary>Observes a recorded child without resubmission after restart.</summary>
    /// <param name="route">Pinned scope.</param>
    /// <param name="active">Running delivery.</param>
    private void Observe(AutomationRoute route, AutomationDelivery active)
    {
        var result = host.Observe(route.Template with { TaskId = active.ChildId });
        if (result.Phase is not (RunPhase.Completed or RunPhase.Failed or RunPhase.Cancelled))
        {
            return;
        }

        var status = result.Phase == RunPhase.Completed ? Completed : Failed;
        Update(active with { Status = status, Detail = $"{active.Source} · {result.Phase}" });
    }

    /// <summary>Applies policy again after asynchronous checks and verifies the route is still current.</summary>
    /// <param name="route">Approved scope.</param>
    /// <param name="item">Queued delivery.</param>
    /// <returns>The dispatch operation.</returns>
    private async Task DispatchAsync(AutomationRoute route, AutomationDelivery item)
    {
        var prompt = route.Rule.Trigger == Schedule ? route.Rule.Prompt : $"{route.Rule.Prompt}\n\nGitHub event: {item.Source}";
        var request = route.Template with { TaskId = Guid.NewGuid(), Prompt = prompt };
        var problem = host.Validate(request);
        if (problem.Length == 0 && route.Rule.RequireClean)
        {
            problem = await launcher.CheckCleanAsync(request);
        }

        if (!Current(item))
        {
            return;
        }

        if (problem.Length == 0)
        {
            problem = host.Validate(request);
        }

        if (problem.Length > 0)
        {
            Update(item with { Status = Blocked, Detail = problem });
            return;
        }

        var prior = route.Rule.Reuse ? Prior(item) : Guid.Empty;
        var active = item with { Status = Running, ChildId = request.TaskId };
        Update(active);
        if (!launcher.Submit(request, prior))
        {
            Update(active with { Status = Blocked, Detail = "The node or prior conversation is unavailable. Review the route before retrying." });
        }
    }

    /// <summary>Checks that the same delivery still awaits dispatch.</summary>
    /// <param name="item">Prior snapshot.</param>
    /// <returns>Whether the precheck still applies.</returns>
    private bool Current(AutomationDelivery item) => !Stopped && Find(item.RouteId).Enabled && Delivery(item.Id) == item;

    /// <summary>Scopes session reuse to one route and one issue or pull request.</summary>
    /// <param name="item">New delivery.</param>
    /// <returns>Last successful child, if any.</returns>
    private Guid Prior(AutomationDelivery item) =>
        Array.FindLast(Deliveries, prior => prior.RouteId == item.RouteId && prior.Number == item.Number && prior.Status == Completed)?.ChildId ?? Guid.Empty;

    /// <summary>Commits a status change.</summary>
    /// <param name="updated">Updated delivery.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private void Update(AutomationDelivery updated) => Save(Routes, Array.ConvertAll(Deliveries, item => item.Id == updated.Id ? updated : item));
}
