// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Machines;

namespace AgentGrid.App.ViewModels;

/// <summary>Reviews a disposable machine quote and tracks its recovery.</summary>
internal sealed class MachineViewModel : ViewModel, IDisposable
{
    /// <summary>Requests an estimate without provisioning.</summary>
    private readonly Func<MachineSpec, CancellationToken, Task<MachineQuote>> _quote;

    /// <summary>Schedules one approved machine.</summary>
    private readonly Func<MachineQuote, bool, CancellationToken, Task<Guid>> _launch;

    /// <summary>Cancels work and requests cleanup.</summary>
    private readonly Func<Guid, Task> _cancel;

    /// <summary>Retries interrupted recovery.</summary>
    private readonly Func<Guid, Task> _retry;

    /// <summary>Reads durable lease state.</summary>
    private readonly Func<IReadOnlyList<MachineLease>> _leases;

    /// <summary>Checks quote expiration.</summary>
    private readonly TimeProvider _clock;

    /// <summary>Notifies this editor of lifecycle changes.</summary>
    private readonly MachineCoordinator? _coordinator;

    /// <summary>Current form operation.</summary>
    private CancellationTokenSource? _operation;

    /// <summary>Changes on every draft edit.</summary>
    private int _version;

    /// <summary>Initializes a new instance of the <see cref="MachineViewModel"/> class.</summary>
    /// <param name="coordinator">The Master lifecycle service.</param>
    internal MachineViewModel(MachineCoordinator coordinator)
        : this(coordinator.QuoteAsync, coordinator.LaunchAsync, coordinator.CancelAsync, coordinator.RetryAsync, () => coordinator.Leases, TimeProvider.System)
    {
        _coordinator = coordinator;
        coordinator.Changed += OnChanged;
    }

    /// <summary>Initializes a new instance of the <see cref="MachineViewModel"/> class.</summary>
    /// <param name="quote">Requests an estimate.</param>
    /// <param name="launch">Schedules approved work.</param>
    /// <param name="cancel">Requests cleanup.</param>
    /// <param name="retry">Retries failed recovery.</param>
    /// <param name="leases">Reads current leases.</param>
    /// <param name="clock">Quote time.</param>
    internal MachineViewModel(
        Func<MachineSpec, CancellationToken, Task<MachineQuote>> quote,
        Func<MachineQuote, bool, CancellationToken, Task<Guid>> launch,
        Func<Guid, Task> cancel,
        Func<Guid, Task> retry,
        Func<IReadOnlyList<MachineLease>> leases,
        TimeProvider clock) =>
        (_quote, _launch, _cancel, _retry, _leases, _clock) = (quote, launch, cancel, retry, leases, clock);

    /// <summary>Gets or sets the trusted provider program.</summary>
    public string Provider { get; set => Edit(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the target image.</summary>
    public string Image { get; set => Edit(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the requested machine size.</summary>
    public string Size { get; set => Edit(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the target region.</summary>
    public string Region { get; set => Edit(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the lifetime in minutes.</summary>
    public string Minutes { get; set => Edit(ref field, value); } = "30";

    /// <summary>Gets or sets the total dollar limit.</summary>
    public string Budget { get; set => Edit(ref field, value); } = "5.00";

    /// <summary>Gets or sets the HTTPS repository URL.</summary>
    public string Repository { get; set => Edit(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the requested branch or commit.</summary>
    public string Revision { get; set => Edit(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the provider agent installed in the image.</summary>
    public string Agent { get; set => Edit(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the task prompt.</summary>
    public string Prompt { get; set => Edit(ref field, value); } = string.Empty;

    /// <summary>Gets the estimate awaiting review.</summary>
    public MachineQuote? Quote { get; private set; }

    /// <summary>Gets whether a quote is available.</summary>
    public bool HasQuote => Quote is not null;

    /// <summary>Gets the total estimate in US dollars.</summary>
    public string Price => Quote is { } quote ? string.Create(CultureInfo.InvariantCulture, $"USD {quote.CostUsd:0.00##########################}") : string.Empty;

    /// <summary>Gets the immutable estimate description.</summary>
    public string Review => Quote is { } quote
        ? string.Create(CultureInfo.InvariantCulture, $"{quote.Summary}\n{quote.Spec.Image} · {quote.Spec.Size} · {quote.Spec.Region}\n")
            + string.Create(CultureInfo.InvariantCulture, $"{quote.Spec.Minutes} minutes · budget USD {quote.Spec.BudgetUsd:0.00##########################}\n{quote.Spec.Repository}\n")
            + string.Create(CultureInfo.InvariantCulture, $"Revision {quote.Spec.Revision} · agent {quote.Spec.Agent}\nQuote expires {quote.ValidUntil:u}")
        : string.Empty;

    /// <summary>Gets whether the operator can approve this quote.</summary>
    public bool CanApprove => !Busy && Quote is { } quote && quote.ValidUntil > _clock.GetUtcNow();

    /// <summary>Gets or sets approval of the current quote only.</summary>
    public bool Consent
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(CanLaunch));
        }
    }

    /// <summary>Gets whether a reviewed machine can be launched.</summary>
    public bool CanLaunch => CanApprove && Consent;

    /// <summary>Gets whether a draft can be quoted.</summary>
    public bool CanQuote => !Busy && TrySpec(out _);

    /// <summary>Gets whether an operation is running.</summary>
    public bool Busy { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); }

    /// <summary>Gets whether the draft can be edited.</summary>
    public bool CanEdit => !Busy;

    /// <summary>Gets the current user feedback.</summary>
    public string Status { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); } = "Choose the machine and task, then request a cost quote.";

    /// <summary>Gets the durable machine history.</summary>
    public MachineLease[] Leases { get; private set; } = [];

    /// <summary>Gets whether any machine has been scheduled.</summary>
    public bool HasLeases => Leases.Length > 0;

    /// <summary>Gets or sets the selected lifecycle record.</summary>
    public MachineLease? Selected
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(CanCancel));
            Raise(nameof(CanRetry));
        }
    }

    /// <summary>Gets whether the selected machine can be cancelled.</summary>
    public bool CanCancel => !Busy && Selected?.CanCancel == true;

    /// <summary>Gets whether failed cleanup can be retried.</summary>
    public bool CanRetry => !Busy && Selected?.CanRetry == true;

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_coordinator is not null)
        {
            _coordinator.Changed -= OnChanged;
        }

        _operation?.Cancel();
        _operation?.Dispose();
    }

    /// <summary>Updates lease history and quote expiration.</summary>
    internal void Refresh()
    {
        var selected = Selected?.Id;
        Leases = [.. _leases()];
        Selected = Array.Find(Leases, lease => lease.Id == selected);
        Raise(nameof(Leases));
        Raise(nameof(HasLeases));
        RaiseState();
    }

    /// <summary>Requests a quote for the current immutable draft.</summary>
    /// <returns>The quote operation.</returns>
    internal async Task QuoteAsync()
    {
        if (!CanQuote || !TrySpec(out var spec))
        {
            Status = "Complete the provider path, image, size, region, HTTPS repository, revision, agent, task and positive lifetime and budget.";
            return;
        }

        var version = _version;
        ClearQuote();
        await RunAsync(
        async token =>
        {
            var quote = await _quote(spec, token);
            if (version != _version || !ValidQuote(quote, spec))
            {
                Status = "The quote is expired, exceeds the budget or no longer matches the draft. Request another quote.";
                return;
            }

            Quote = quote;
            RaiseQuote();
            Status = "Review the estimate and task below, then approve provisioning.";
        },
        "Requesting an estimate…");
    }

    /// <summary>Schedules only the exact approved quote.</summary>
    /// <returns>The submission.</returns>
    internal async Task LaunchAsync()
    {
        if (!CanLaunch || Quote is not { } quote)
        {
            if (Selected is null || HasQuote)
            {
                Status = "Request a current quote and approve it before launching.";
            }

            return;
        }

        ClearQuote();
        await RunAsync(
        async token =>
        {
            var id = await _launch(quote, true, token);
            Refresh();
            Selected = Array.Find(Leases, lease => lease.Id == id);
            Status = "Machine scheduled. Follow provisioning, task progress and cleanup in Machine history.";
        },
        "Scheduling the approved machine…");
    }

    /// <summary>Requests work recovery followed by resource release.</summary>
    /// <returns>The cancellation.</returns>
    internal async Task CancelSelectedAsync()
    {
        if (!CanCancel || Selected is not { } lease)
        {
            return;
        }

        await RunAsync(
        async _ =>
        {
            await _cancel(lease.Id);
            Status = "Cancellation requested. Follow recovery and release in Machine history.";
        },
        "Recovering work and releasing the selected machine…");
    }

    /// <summary>Retries failed recovery and resource release.</summary>
    /// <returns>The recovery operation.</returns>
    internal async Task RetrySelectedAsync()
    {
        if (!CanRetry || Selected is not { } lease)
        {
            return;
        }

        await RunAsync(
        async _ =>
        {
            await _retry(lease.Id);
            Status = "Recovery retry requested. Check the lease status before closing.";
        },
        "Retrying recovery and release…");
    }

    /// <summary>Cancels a quote or submission request.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void CancelOperation() => _operation?.Cancel();

    /// <summary>Disables approval when the quote expires.</summary>
    internal void CheckExpiration()
    {
        if (Quote is { } quote && quote.ValidUntil <= _clock.GetUtcNow())
        {
            Consent = false;
        }

        RaiseState();
    }

    /// <summary>Requires an HTTPS repository with account credentials supplied separately.</summary>
    /// <param name="text">Repository URL.</param>
    /// <returns>Whether the URL may be quoted.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ValidRepository(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0;

    /// <summary>Builds a typed draft only after validating local input.</summary>
    /// <param name="spec">The validated draft.</param>
    /// <returns>Whether the input can be reviewed.</returns>
    private bool TrySpec(out MachineSpec spec)
    {
        spec = null!;
        if (!HasFields() || !TryLimits(out var minutes, out var budget) || !ValidRepository(Repository))
        {
            return false;
        }

        spec = new(Provider, Image, Size, Region, minutes, budget, Repository, Revision, Agent, Prompt);
        return true;
    }

    /// <summary>Checks required machine and task values.</summary>
    /// <returns>Whether each required field is filled.</returns>
    private bool HasFields() =>
        Path.IsPathFullyQualified(Provider) && !string.IsNullOrWhiteSpace(Image) && !string.IsNullOrWhiteSpace(Size)
        && !string.IsNullOrWhiteSpace(Region) && !string.IsNullOrWhiteSpace(Revision) && !string.IsNullOrWhiteSpace(Agent) && !string.IsNullOrWhiteSpace(Prompt);

    /// <summary>Reads positive lifetime and budget values.</summary>
    /// <param name="minutes">The lease duration.</param>
    /// <param name="budget">Maximum total cost.</param>
    /// <returns>Whether both values can be quoted.</returns>
    private bool TryLimits(out int minutes, out decimal budget)
    {
        budget = 0;
        return int.TryParse(Minutes, NumberStyles.None, CultureInfo.InvariantCulture, out minutes) && minutes > 0
            && decimal.TryParse(Budget, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out budget) && budget > 0;
    }

    /// <summary>Verifies that the quote describes the complete current request.</summary>
    /// <param name="quote">The returned quote.</param>
    /// <param name="spec">The requested draft.</param>
    /// <returns>Whether this quote may be reviewed.</returns>
    private bool ValidQuote(MachineQuote quote, MachineSpec spec) =>
        quote.Spec == spec && quote.Id != Guid.Empty && quote.CostUsd >= 0 && quote.CostUsd <= spec.BudgetUsd && quote.ValidUntil > _clock.GetUtcNow();

    /// <summary>Invalidates reviewed input whenever any field changes.</summary>
    /// <param name="field">The property storage.</param>
    /// <param name="value">New text.</param>
    /// <param name="name">Property name.</param>
    private void Edit(ref string field, string value, [CallerMemberName] string name = "")
    {
        if (!Set(ref field, value, name))
        {
            return;
        }

        _version++;
        ClearQuote();
        Raise(nameof(CanQuote));
        Status = "Draft changed. Request a new cost quote before launching.";
    }

    /// <summary>Removes stale approval.</summary>
    private void ClearQuote()
    {
        Consent = false;
        Quote = null;
        RaiseQuote();
    }

    /// <summary>Updates all derived review text.</summary>
    private void RaiseQuote()
    {
        Raise(nameof(Quote));
        Raise(nameof(HasQuote));
        Raise(nameof(Price));
        Raise(nameof(Review));
        RaiseState();
    }

    /// <summary>Updates action availability.</summary>
    private void RaiseState()
    {
        Raise(nameof(CanQuote));
        Raise(nameof(CanApprove));
        Raise(nameof(CanLaunch));
        Raise(nameof(CanEdit));
        Raise(nameof(CanCancel));
        Raise(nameof(CanRetry));
    }

    /// <summary>Refreshes lifecycle updates on the owning dispatcher.</summary>
    /// <param name="sender">The coordinator.</param>
    /// <param name="args">Change notification.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnChanged(object? sender, EventArgs args) => Refresh();

    /// <summary>Runs a user action and presents recoverable failures.</summary>
    /// <param name="action">User action.</param>
    /// <param name="status">Progress text.</param>
    /// <returns>The completed action.</returns>
    private async Task RunAsync(Func<CancellationToken, Task> action, string status)
    {
        if (Busy)
        {
            return;
        }

        using var operation = new CancellationTokenSource();
        _operation = operation;
        Busy = true;
        Status = status;
        RaiseState();
        try
        {
            await action(operation.Token);
        }
        catch (OperationCanceledException)
        {
            Status = "Request cancelled. Check Machine history for any scheduled work.";
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Status = $"Could not finish. {error.Message}";
        }
        finally
        {
            _operation = null;
            Busy = false;
            Refresh();
        }
    }
}
