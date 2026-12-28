// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.App.Services.Workflows;

namespace AgentGrid.App.Services.Automation;

/// <summary>Processes schedules and signed events on the Master dispatcher.</summary>
/// <param name="folder">Private Master profile.</param>
/// <param name="host">Task observation and policy.</param>
/// <param name="launcher">Git checks and task launch.</param>
/// <param name="clock">UTC clock.</param>
internal sealed partial class AutomationCoordinator(string folder, IWorkflowHost host, IAutomationHost launcher, TimeProvider clock)
{
    /// <summary>Default loopback port.</summary>
    internal const int Port = 47_837;

    /// <summary>Cron identifier.</summary>
    private const string Schedule = "cron";

    /// <summary>Issues identifier.</summary>
    private const string Issues = "issues";

    /// <summary>Pull_request identifier.</summary>
    private const string Pull = "pull_request";

    /// <summary>Check_run identifier.</summary>
    private const string CheckRun = "check_run";

    /// <summary>Pending identifier.</summary>
    private const string Pending = "Pending";

    /// <summary>Waiting for check identifier.</summary>
    private const string Waiting = "Waiting for check";

    /// <summary>Running identifier.</summary>
    private const string Running = "Running";

    /// <summary>Blocked identifier.</summary>
    private const string Blocked = "Blocked";

    /// <summary>Failed identifier.</summary>
    private const string Failed = "Failed";

    /// <summary>Completed identifier.</summary>
    private const string Completed = "Completed";

    /// <summary>Skipped identifier.</summary>
    private const string Skipped = "Skipped";

    /// <summary>Check failed identifier.</summary>
    private const string CheckFailed = "Check failed";

    /// <summary>Superseded identifier.</summary>
    private const string Expired = "Superseded";

    /// <summary>Private storage.</summary>
    private readonly AutomationStore _store = new(folder);

    /// <summary>Last committed snapshot.</summary>
    private AutomationJournal _state = new AutomationStore(folder).Load();

    /// <summary>Prevents overlapping dispatcher ticks.</summary>
    private bool _busy;

    /// <summary>Signals a committed route or delivery change.</summary>
    internal event EventHandler? Changed;

    /// <summary>Gets the approved routes.</summary>
    internal AutomationRoute[] Routes => _state.Routes;

    /// <summary>Gets the ordered delivery history.</summary>
    internal AutomationDelivery[] Deliveries => _state.Deliveries;

    /// <summary>Gets or sets the listener status.</summary>
    internal string ListenerStatus { get; set; } = "No enabled webhook routes.";

    /// <summary>Gets or sets whether shutdown has started.</summary>
    internal bool Stopped { get; set; }

    /// <summary>Captures a trigger and its scope.</summary>
    /// <param name="rule">Editor values.</param>
    /// <exception cref="InvalidOperationException">Invalid settings.</exception>
    internal void Create(AutomationRule rule)
    {
        const int maxName = 100;
        const int maxPrompt = 8000;
        if (string.IsNullOrWhiteSpace(rule.Name) || rule.Name.Length > maxName || string.IsNullOrWhiteSpace(rule.Prompt) || rule.Prompt.Length > maxPrompt)
        {
            throw new InvalidOperationException("Use a route name up to 100 characters and instructions up to 8,000 characters.");
        }

        if (rule.Trigger != Schedule)
        {
            RequireHook(rule);
        }
        else
        {
            rule = rule with { Secret = string.Empty, Repository = string.Empty, Action = string.Empty, Check = string.Empty };
        }

        var template = host.Capture(rule.Prompt);
        if (rule.RequireClean && template.Project is null)
        {
            throw new InvalidOperationException("Choose a Git project before requiring a clean checkout.");
        }

        var route = new AutomationRoute(Guid.NewGuid(), rule, template, true, Next(rule));
        Save([.. Routes, route], Deliveries);
    }

    /// <summary>Enables future deliveries or retires pending work.</summary>
    /// <param name="routeId">Route identity.</param>
    /// <param name="enabled">New state.</param>
    internal void Enable(Guid routeId, bool enabled)
    {
        var route = Find(routeId);
        if (route.Enabled == enabled)
        {
            return;
        }

        var updated = route with { Enabled = enabled, Due = enabled ? Next(route.Rule) : default };
        var history = Array.ConvertAll(Deliveries, item => item.RouteId == routeId && item.Status is Pending or Waiting or CheckFailed
            ? item with { Status = Skipped, Detail = "Route disabled." }
            : item);
        Save(Replace(updated), history);
    }

    /// <summary>Queues a fresh attempt for an eligible delivery.</summary>
    /// <param name="deliveryId">Original attempt.</param>
    /// <exception cref="InvalidOperationException">The delivery is no longer eligible.</exception>
    internal void Retry(Guid deliveryId)
    {
        var previous = Delivery(deliveryId);
        if (previous.Status is not (Blocked or Failed) || !Find(previous.RouteId).Enabled
            || Array.Exists(Deliveries, item => item.RetryOf == deliveryId))
        {
            throw new InvalidOperationException("Retry the most recent failed or blocked attempt on an enabled route.");
        }

        var retry = previous with
        {
            Id = Guid.NewGuid(),
            At = clock.GetUtcNow(),
            RetryOf = deliveryId,
            Status = Pending,
            ChildId = Guid.Empty,
            Detail = previous.Source,
        };
        Save(Routes, [.. Deliveries, retry]);
    }

    /// <summary>Opens a delivered task.</summary>
    /// <param name="deliveryId">Delivery identity.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal void Open(Guid deliveryId) => host.OpenChild(Delivery(deliveryId).ChildId);

    /// <summary>Validates the hook filter and credentials.</summary>
    /// <param name="rule">Proposed hook.</param>
    /// <exception cref="InvalidOperationException">Unsupported trigger.</exception>
    private static void RequireHook(AutomationRule rule)
    {
        const int minimum = 32;
        const int maximum = 256;
        if (rule.Trigger is not (Issues or Pull) || !RepositoryAllowed(rule.Repository) || !Label(rule.Action))
        {
            throw new InvalidOperationException("Choose issues or pull_request and enter owner/repository and one exact action.");
        }

        if (string.IsNullOrWhiteSpace(rule.Secret) || Encoding.UTF8.GetByteCount(rule.Secret) is < minimum or > maximum)
        {
            throw new InvalidOperationException("Use a random webhook secret of 32 to 256 UTF-8 bytes.");
        }

        if (!CheckAllowed(rule, maximum))
        {
            throw new InvalidOperationException("Only pull requests support a named check. Use its exact name without surrounding spaces.");
        }
    }

    /// <summary>Limits named checks to pull requests.</summary>
    /// <param name="rule">Trigger.</param>
    /// <param name="maximum">Name limit.</param>
    /// <returns>Whether the filter is valid.</returns>
    private static bool CheckAllowed(AutomationRule rule, int maximum) =>
        rule.Check.Length == 0 || (rule.Check.Length <= maximum && rule.Trigger == Pull && rule.Check.Trim().Length == rule.Check.Length);

    /// <summary>Requires both repository components.</summary>
    /// <param name="repository">GitHub slug.</param>
    /// <returns>Whether it is a repository name.</returns>
    private static bool RepositoryAllowed(string repository) => repository.Split('/') is [var owner, var repo] && Label(owner) && Label(repo);

    /// <summary>Checks a GitHub identifier.</summary>
    /// <param name="value">Identifier.</param>
    /// <returns>Whether the value is safe for event metadata.</returns>
    private static bool Label(string value)
    {
        const int limit = 100;
        return value.Length is > 0 and <= limit && Array.TrueForAll(value.ToCharArray(), static c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-');
    }

    /// <summary>Computes the next scheduled delivery.</summary>
    /// <param name="rule">Trigger.</param>
    /// <returns>UTC due time or default for webhooks.</returns>
    private DateTimeOffset Next(AutomationRule rule) => rule.Trigger == Schedule ? AutomationCron.Next(rule.Cron, rule.Zone, clock.GetUtcNow()) : default;

    /// <summary>Looks up a route.</summary>
    /// <param name="id">Route ID.</param>
    /// <returns>The route.</returns>
    /// <exception cref="InvalidOperationException">The route does not exist.</exception>
    private AutomationRoute Find(Guid id) => Array.Find(Routes, route => route.Id == id) ?? throw new InvalidOperationException("Select a saved route.");

    /// <summary>Looks up a delivery.</summary>
    /// <param name="id">Delivery ID.</param>
    /// <returns>The delivery.</returns>
    /// <exception cref="InvalidOperationException">The delivery does not exist.</exception>
    private AutomationDelivery Delivery(Guid id) => Array.Find(Deliveries, item => item.Id == id) ?? throw new InvalidOperationException("Select a saved delivery.");

    /// <summary>Replaces one route.</summary>
    /// <param name="updated">Replacement.</param>
    /// <returns>New snapshot.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private AutomationRoute[] Replace(AutomationRoute updated) => Array.ConvertAll(Routes, item => item.Id == updated.Id ? updated : item);

    /// <summary>Commits all state before publishing it.</summary>
    /// <param name="routes">Updated routes.</param>
    /// <param name="history">Updated ledger.</param>
    private void Save(AutomationRoute[] routes, AutomationDelivery[] history)
    {
        var next = new AutomationJournal(Guid.NewGuid(), routes, history);
        _store.Save(_state.Revision, next);
        _state = next;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
