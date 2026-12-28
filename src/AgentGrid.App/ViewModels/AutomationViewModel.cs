// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Automation;

namespace AgentGrid.App.ViewModels;

/// <summary>Edits automation rules and reviews their delivery history.</summary>
/// <param name="coordinator">Durable automation owner.</param>
internal sealed class AutomationViewModel(AutomationCoordinator coordinator) : ViewModel
{
    /// <summary>Gets the available trigger types.</summary>
    public string[] Triggers { get; } = ["cron", "issues", "pull_request"];

    /// <summary>Gets the saved routes.</summary>
    public AutomationRoute[] Routes { get; private set; } = [];

    /// <summary>Gets the selected route's deliveries.</summary>
    public AutomationDelivery[] History { get; private set; } = [];

    /// <summary>Gets or sets the route being inspected.</summary>
    public AutomationRoute? SelectedRoute
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            RefreshHistory();
            Raise(nameof(HasRoute));
            Raise(nameof(HookUrl));
            Raise(nameof(HasHook));
            Raise(nameof(RouteSummary));
            Raise(nameof(ToggleLabel));
        }
    }

    /// <summary>Gets or sets the delivery being inspected.</summary>
    public AutomationDelivery? SelectedDelivery
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(CanRetry));
            Raise(nameof(CanOpen));
            Raise(nameof(DeliveryDetail));
        }
    }

    /// <summary>Gets or sets the new rule name.</summary>
    public string Name { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the task instructions.</summary>
    public string Prompt { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the trigger type.</summary>
    public string Trigger
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(IsCron));
            Raise(nameof(IsHook));
            Raise(nameof(IsPullRequest));
        }
    } = "cron";

    /// <summary>Gets or sets the five-field cron expression.</summary>
    public string Cron { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); } = "0 9 * * 1-5";

    /// <summary>Gets or sets the explicit time zone identifier.</summary>
    public string Zone { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); } = TimeZoneInfo.Local.Id;

    /// <summary>Gets or sets the exact repository owner/name.</summary>
    public string Repository { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the exact webhook action.</summary>
    public string HookAction { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); } = "opened";

    /// <summary>Gets or sets the optional required check name.</summary>
    public string Check { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the new webhook secret, cleared after creation.</summary>
    public string Secret { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets whether to reuse a successful session.</summary>
    public bool Reuse { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); }

    /// <summary>Gets or sets whether dispatch requires a clean Git tree.</summary>
    public bool RequireClean { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); }

    /// <summary>Gets the status feedback.</summary>
    public string Message { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the local listener status.</summary>
    public string ListenerStatus => coordinator.ListenerStatus;

    /// <summary>Gets whether the schedule editor is applicable.</summary>
    public bool IsCron => Trigger == "cron";

    /// <summary>Gets whether webhook fields are applicable.</summary>
    public bool IsHook => !IsCron;

    /// <summary>Gets whether checks are applicable.</summary>
    public bool IsPullRequest => Trigger == "pull_request";

    /// <summary>Gets whether a route is selected.</summary>
    public bool HasRoute => SelectedRoute is not null;

    /// <summary>Gets the action for the selected route.</summary>
    public string ToggleLabel => SelectedRoute?.Enabled == true ? "Pause automation" : "Enable automation";

    /// <summary>Gets whether the selected rule has a receiver.</summary>
    public bool HasHook => SelectedRoute is { Rule.Trigger: not "cron" };

    /// <summary>Gets the copyable webhook destination.</summary>
    public string HookUrl => SelectedRoute is { Rule.Trigger: not "cron" } route ? $"http://127.0.0.1:47837/agentgrid/hooks/{route.Id:N}" : string.Empty;

    /// <summary>Gets the selected rule's public configuration.</summary>
    public string RouteSummary => SelectedRoute is { } route ? Summary(route) : "Select an automation to inspect its configuration and deliveries.";

    /// <summary>Gets whether the selected delivery may be retried.</summary>
    public bool CanRetry => SelectedDelivery?.Status is "Failed" or "Blocked";

    /// <summary>Gets whether the delivery has a child task.</summary>
    public bool CanOpen => SelectedDelivery is { ChildId: var id } && id != Guid.Empty;

    /// <summary>Gets the delivery result.</summary>
    public string DeliveryDetail => SelectedDelivery?.Detail ?? "Select a delivery to view its result.";

    /// <summary>Refreshes durable snapshots without exposing stored secrets.</summary>
    internal void Refresh()
    {
        var id = SelectedRoute?.Id;
        Routes = coordinator.Routes;
        Raise(nameof(Routes));
        AutomationRoute? selected = null;
        foreach (var route in Routes)
        {
            if (route.Id != id)
            {
                continue;
            }

            selected = route;
            break;
        }

        SelectedRoute = selected ?? (Routes.Length == 0 ? null : Routes[0]);
        RefreshHistory();
        Raise(nameof(ListenerStatus));
    }

    /// <summary>Creates a rule using the current project and orchestrator.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Create() => Execute(() =>
    {
        coordinator.Create(new(
            Name.Trim(),
            Prompt.Trim(),
            Trigger,
            Cron.Trim(),
            Zone.Trim(),
            Repository.Trim(),
            HookAction.Trim(),
            IsPullRequest ? Check.Trim() : string.Empty,
            Reuse,
            RequireClean,
            IsHook ? Secret : string.Empty));
        Secret = string.Empty;
        Routes = coordinator.Routes;
        SelectedRoute = Routes[^1];
        Message = "Automation created with the current project and orchestrator.";
    });

    /// <summary>Changes the selected automation's enabled state.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Toggle() => Execute(() =>
    {
        if (SelectedRoute is { } route)
        {
            coordinator.Enable(route.Id, !route.Enabled);
        }
    });

    /// <summary>Retries a failed or blocked delivery.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Retry() => Execute(() =>
    {
        if (CanRetry && SelectedDelivery is { } delivery)
        {
            coordinator.Retry(delivery.Id);
        }
    });

    /// <summary>Opens the selected delivery's child conversation.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Open() => Execute(() =>
    {
        if (CanOpen && SelectedDelivery is { } delivery)
        {
            coordinator.Open(delivery.Id);
        }
    });

    /// <summary>Describes one approved scope.</summary>
    /// <param name="route">The selection.</param>
    /// <returns>Public route settings.</returns>
    private static string Summary(AutomationRoute route)
    {
        var enabled = route.Enabled ? "Enabled" : "Paused";
        var session = route.Rule.Reuse ? "Reuse session" : "New conversation";
        var clean = route.Rule.RequireClean ? " · Clean checkout required" : string.Empty;
        return $"{route.Rule.Name}   ·   {enabled}\n{Describe(route)}\n{session}{clean}";
    }

    /// <summary>Describes a trigger and its next UTC instant.</summary>
    /// <param name="route">Selected route.</param>
    /// <returns>The display summary.</returns>
    private static string Describe(AutomationRoute route)
    {
        var rule = route.Rule;
        if (rule.Trigger == "cron")
        {
            var due = route.Enabled ? $" · Next run {route.Due:u}" : string.Empty;
            return $"{rule.Cron} · {rule.Zone}{due}";
        }

        var check = rule.Check.Length > 0 ? $" · Wait for {rule.Check}" : string.Empty;
        return $"{rule.Repository} · {rule.Trigger} · {rule.Action}{check}";
    }

    /// <summary>Filters history to the selected route while preserving selection.</summary>
    private void RefreshHistory()
    {
        var id = SelectedDelivery?.Id;
        var history = new List<AutomationDelivery>();
        AutomationDelivery? selected = null;
        foreach (var delivery in coordinator.Deliveries)
        {
            if (delivery.RouteId != SelectedRoute?.Id)
            {
                continue;
            }

            history.Add(delivery);
            if (delivery.Id != id)
            {
                continue;
            }

            selected = delivery;
        }

        history.Sort(static (left, right) => right.At.CompareTo(left.At));
        History = [.. history];
        Raise(nameof(History));
        SelectedDelivery = selected ?? (History.Length == 0 ? null : History[0]);
    }

    /// <summary>Reports expected persistence and validation failures.</summary>
    /// <param name="action">Operation to execute.</param>
    private void Execute(Action action)
    {
        try
        {
            Message = string.Empty;
            action();
            Refresh();
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            Message = exception.Message;
        }
    }
}
