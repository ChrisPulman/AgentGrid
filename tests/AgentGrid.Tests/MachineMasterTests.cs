// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Machines;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;

namespace AgentGrid.Tests;

/// <summary>Exercises reviewed machine costs, stale quotes and cleanup actions in the Master.</summary>
internal sealed class MachineMasterTests
{
    /// <summary>The window section selector.</summary>
    private const string Tabs = "MachineTabs";

    /// <summary>The disposable test repository.</summary>
    private const string Repository = "https://example.invalid/project.git";

    /// <summary>The image in the fixture.</summary>
    private const string Image = "linux-agent";

    /// <summary>The task in the fixture.</summary>
    private const string Prompt = "Run the project tests and report the result.";

    /// <summary>Default lease duration.</summary>
    private const int Lifetime = 30;

    /// <summary>The quote cost.</summary>
    private const decimal Cost = 1.25M;

    /// <summary>The total dollar budget.</summary>
    private const decimal Budget = 5;

    /// <summary>Moves beyond the one-minute quote validity.</summary>
    private const int ExpirationMinutes = 2;

    /// <summary>Fixture provider path used only by injected operations.</summary>
    private static readonly string _provider = Path.Combine(Path.GetTempPath(), "machine-fixture");

    /// <summary>Edits and expiration remove approval, and one reviewed launch selects its durable record.</summary>
    /// <returns>The review checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReviewedQuote() => HeadlessApp.RunAsync(static async () =>
    {
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var clock = new ManualTime();
        var history = new List<MachineLease>();
        var launches = new List<MachineQuote>();
        using var model = Model(
            clock,
            (quote, approved, token) =>
            {
                launches.Add(quote);
                history.Add(new(quote.Id, quote, clock.GetUtcNow().AddMinutes(quote.Spec.Minutes), MachineCoordinator.Running, "Running task in its checkout.", string.Empty));
                return Task.FromResult(quote.Id);
            },
            () => history);
        var window = new MachineWindow(model);
        window.Show();
        try
        {
            await model.LaunchAsync();
            await Assert.That(launches).IsEmpty();
            await model.QuoteAsync();
            model.Consent = true;
            await Assert.That(model.CanLaunch).IsTrue();
            model.Region = "another-region";
            await Assert.That(model.HasQuote).IsFalse();
            await Assert.That(model.Consent).IsFalse();
            await model.QuoteAsync();
            model.Consent = true;
            clock.Advance(TimeSpan.FromMinutes(ExpirationMinutes));
            model.CheckExpiration();
            await Assert.That(model.CanLaunch).IsFalse();
            await model.LaunchAsync();
            await Assert.That(launches).IsEmpty();
            await model.QuoteAsync();
            model.Consent = true;
            await Assert.That(model.Review).Contains(Repository);
            await Assert.That(model.Price).IsEqualTo("USD 1.25");
            window.FindControl<ScrollViewer>("MachineForm")!.ScrollToEnd();
            await Pictures.SaveAsync(window, "machine-review");
            window.OnLaunch(null, new());
            await Wait.UntilAsync(() => window.FindControl<TabControl>(Tabs)!.SelectedIndex == 1);
            await model.LaunchAsync();
            await Assert.That(launches).HasSingleItem();
            await Assert.That(launches[0].Spec.Prompt).IsEqualTo(Prompt);
            await Assert.That(model.Consent).IsFalse();
            await Assert.That(model.HasQuote).IsFalse();
            await Assert.That(model.Selected!.Id).IsEqualTo(history[0].Id);
            await Assert.That(model.Status).Contains("Machine scheduled");
            await Pictures.SaveAsync(window, "machine-running");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>A quote arriving after a draft edit is rejected, and cancellation restores editable controls.</summary>
    /// <returns>The operation checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task StaleQuoteAndCancellation() => HeadlessApp.RunAsync(static async () =>
    {
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var clock = new ManualTime();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<MachineQuote>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        using var model = Model(clock, quote: async (spec, token) =>
        {
            attempts++;
            _ = started.TrySetResult();
            if (attempts == 1)
            {
                return await response.Task;
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Offer(spec, clock);
        });
        var window = new MachineWindow(model);
        window.Show();
        try
        {
            var spec = Spec();
            var pending = model.QuoteAsync();
            await started.Task;
            model.Image = "changed-image";
            response.SetResult(Offer(spec, clock));
            await pending;
            await Assert.That(model.HasQuote).IsFalse();
            await Assert.That(model.Status).Contains("no longer matches");
            pending = model.QuoteAsync();
            await Assert.That(model.Busy).IsTrue();
            model.CancelOperation();
            await pending;
            await Assert.That(model.Busy).IsFalse();
            await Assert.That(model.CanEdit).IsTrue();
            await Assert.That(model.Status).Contains("cancelled");
            window.FindControl<TabControl>(Tabs)!.SelectedIndex = 1;
            await Pictures.SaveAsync(window, "machine-empty");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>The selected lease identity controls cancellation and recovery retries.</summary>
    /// <returns>The history checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CleanupActions() => HeadlessApp.RunAsync(static async () =>
    {
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var clock = new ManualTime();
        var quote = Offer(Spec(), clock);
        var running = new MachineLease(Guid.NewGuid(), quote, clock.GetUtcNow(), MachineCoordinator.Running, "Task active.", string.Empty);
        var cleanup = new MachineLease(Guid.NewGuid(), quote, clock.GetUtcNow(), MachineCoordinator.CleanupNeeded, "Release needs another attempt.", "/recovered/project.bundle");
        var cancelled = Guid.Empty;
        var retried = Guid.Empty;
        using var model = Model(
            clock,
            leases: () => [running, cleanup],
            cancel: id =>
            {
                cancelled = id;
                return Task.CompletedTask;
            },
            retry: id =>
            {
                retried = id;
                return Task.CompletedTask;
            });
        var window = new MachineWindow(model);
        window.Show();
        try
        {
            model.Refresh();
            await model.CancelSelectedAsync();
            await Assert.That(cancelled).IsEqualTo(Guid.Empty);
            model.Selected = running;
            await model.CancelSelectedAsync();
            await Assert.That(cancelled).IsEqualTo(running.Id);
            model.Selected = cleanup;
            await Assert.That(model.CanCancel).IsFalse();
            await Assert.That(model.CanRetry).IsTrue();
            await model.RetrySelectedAsync();
            await Assert.That(retried).IsEqualTo(cleanup.Id);
            window.FindControl<TabControl>(Tabs)!.SelectedIndex = 1;
            await Pictures.SaveAsync(window, "machine-cleanup");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Builds one complete editor with replaceable service operations.</summary>
    /// <param name="clock">Test clock.</param>
    /// <param name="launch">Launch receiver.</param>
    /// <param name="leases">History source.</param>
    /// <param name="quote">Quote source.</param>
    /// <param name="cancel">Cancel receiver.</param>
    /// <param name="retry">Retry receiver.</param>
    /// <returns>The configured editor.</returns>
    private static MachineViewModel Model(
        TimeProvider clock,
        Func<MachineQuote, bool, CancellationToken, Task<Guid>>? launch = null,
        Func<IReadOnlyList<MachineLease>>? leases = null,
        Func<MachineSpec, CancellationToken, Task<MachineQuote>>? quote = null,
        Func<Guid, Task>? cancel = null,
        Func<Guid, Task>? retry = null) =>
        new(
            quote ?? ((spec, token) => Task.FromResult(Offer(spec, clock))),
            launch ?? (static (offer, approved, token) => Task.FromResult(offer.Id)),
            cancel ?? (static _ => Task.CompletedTask),
            retry ?? (static _ => Task.CompletedTask),
            leases ?? (static () => []),
            clock)
        {
            Provider = _provider,
            Image = Image,
            Size = "small",
            Region = "region",
            Minutes = "30",
            Budget = "5.00",
            Repository = Repository,
            Revision = "main",
            Agent = "codex",
            Prompt = Prompt,
        };

    /// <summary>Builds the complete input used by the editor.</summary>
    /// <returns>The draft.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static MachineSpec Spec() => new(_provider, Image, "small", "region", Lifetime, Budget, Repository, "main", "codex", Prompt);

    /// <summary>Creates a short-lived fixture quote.</summary>
    /// <param name="spec">Quoted input.</param>
    /// <param name="clock">Quote time.</param>
    /// <returns>The quote.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static MachineQuote Offer(MachineSpec spec, TimeProvider clock) =>
        new(Guid.NewGuid(), spec, Cost, clock.GetUtcNow().AddMinutes(1), "One isolated task machine with recovery and release.");
}
