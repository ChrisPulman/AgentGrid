// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;
using AgentGrid.Core.Updates;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.Settings;
using ReactiveUI.Primitives.Signals;

namespace AgentGrid.Engine.Updates;

/// <summary>Accepts newer versions of AgentGrid from masters. It checks and tries them before the running version makes room.</summary>
/// <param name="home">The node's folder.</param>
/// <param name="setup">How the running program can be updated, or <see langword="null"/> when it cannot.</param>
/// <param name="files">The files that masters send.</param>
/// <param name="owner">The owner's settings.</param>
/// <param name="tryHold">Stops the host for its update when it has time for that. Without a request the host works as usual again.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class UpdateService(
    string home,
    UpdateSetup? setup,
    FileStore files,
    OwnerSettings owner,
    Func<UpdateHold?, bool> tryHold,
    TimeProvider timeProvider) : IDisposable
{
    /// <summary>How often a version is tried before the host gives up on it.</summary>
    private const int MaxAttempts = 3;

    /// <summary>How often to look what there is to do.</summary>
    private static readonly TimeSpan _interval = TimeSpan.FromSeconds(1);

    /// <summary>How long to wait before a version is tried again.</summary>
    private static readonly TimeSpan _pause = TimeSpan.FromHours(1);

    /// <summary>How long the last words to the masters may take.</summary>
    private static readonly TimeSpan _farewell = TimeSpan.FromMilliseconds(500);

    /// <summary>Lets one offer in at a time.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>What the masters see.</summary>
    private readonly StateSignal<UpdateStatus> _status = new(UpdateStatus.None);

    /// <summary>Ends when the program has to start again.</summary>
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The version on its way.</summary>
    private UpdateJob? _job;

    /// <summary>The versions that did not work.</summary>
    private UpdateFailure[] _failures = setup?.Program.LoadFailures() ?? [];

    /// <summary>Since when the update waits for the agents, as a timestamp, or zero.</summary>
    private long _waitingSince;

    /// <summary>Whether the last look at the version asked the host to stop.</summary>
    private bool _isHolding;

    /// <summary>The version whose files are ready to take the place of the running ones, or an empty string.</summary>
    private string _next = string.Empty;

    /// <summary>Gets how far the update is.</summary>
    public StateSignal<UpdateStatus> Status => _status;

    /// <summary>Gets a task that ends when the program has to stop and start again.</summary>
    public Task Ready => _ready.Task;

    /// <inheritdoc/>
    public void Dispose()
    {
        _status.Dispose();
        _gate.Dispose();
    }

    /// <summary>Looks at a version that a master offers.</summary>
    /// <param name="offer">The offer.</param>
    /// <param name="isOwner">Whether it comes from the owner of this host.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>What this host needs or does.</returns>
    /// <exception cref="InvalidDataException">The version does not come from the publisher.</exception>
    internal async Task<UpdateStatus> OfferAsync(UpdateOffer offer, bool isOwner, CancellationToken cancellationToken)
    {
        if (setup is null)
        {
            return new(UpdateState.Refused, string.Empty, "This host cannot update itself.", []);
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var package = offer.Package.Length > 0 ? UpdatePackage.Read(offer.Package, setup.Trust) : null;
            if (Volatile.Read(ref _job) is { } job && (package is null || !ReleaseVersion.IsNewer(package.Version, job.Package.Version)))
            {
                Encourage(job, offer.Wish, isOwner);
                return Describe(job, setup.Route);
            }

            if (package is null || !ReleaseVersion.IsNewer(package.Version, ProgramVersion.Current))
            {
                return package is null ? _status.Value : UpdateStatus.None;
            }

            return Accept(package, offer.Wish, isOwner, setup);
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Brings versions into the host as long as it runs.</summary>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <returns>A task that ends with the host, or when it has to start again.</returns>
    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        if (setup is null)
        {
            return;
        }

        using var timer = new PeriodicTimer(_interval);
        while (!_ready.Task.IsCompleted && await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            var wasHolding = _isHolding;
            _isHolding = false;

            // Only a version that is still wanted, complete and checked at the last look may be installed when the host stops.
            _next = string.Empty;
            if (setup.Program.IsReplaced)
            {
                // The owner or an installer was faster. What runs here is not what is installed.
                await RestartAsync(_status.Value.Version, Volatile.Read(ref _job)?.Wish ?? UpdateWish.None, hasOtherProtocol: false, cancellationToken).ConfigureAwait(false);
            }
            else if (Volatile.Read(ref _job) is { } job)
            {
                await AdvanceAsync(job, setup, cancellationToken).ConfigureAwait(false);
            }

            if (wasHolding && !_isHolding)
            {
                // The update waits for something else now, so the host must not keep agents away for it.
                _ = tryHold(null);
            }
        }
    }

    /// <summary>Replaces the programs once the host has stopped. Nothing uses the node's folder at that moment.</summary>
    /// <returns>A task that ends when the program can start again.</returns>
    internal async Task FinishAsync()
    {
        if (setup is null || _next.Length == 0 || setup.Route != UpdateRoute.InPlace || setup.Program.IsReplaced)
        {
            return;
        }

        // The owner may have changed their mind a moment ago.
        _ = owner.Reload();
        if (Volatile.Read(ref _job) is not { } job || !IsAllowed(job))
        {
            return;
        }

        try
        {
            await setup.Program.SwitchAsync(_next).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The old version is still there. It starts again and tells the masters.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Adds what a master or the owner wants to a version that is on its way.</summary>
    /// <param name="job">The version.</param>
    /// <param name="wish">What they want.</param>
    /// <param name="isOwner">Whether it is the owner.</param>
    private static void Encourage(UpdateJob job, UpdateWish wish, bool isOwner)
    {
        job.Wish |= isOwner ? wish : wish & ~UpdateWish.Approve;
        if ((wish & UpdateWish.Retry) == UpdateWish.None)
        {
            return;
        }

        job.Attempts = 0;
        job.NotBefore = default;
    }

    /// <summary>Tells how far a version is that was on its way before.</summary>
    /// <param name="job">The version.</param>
    /// <param name="route">Who replaces the programs.</param>
    /// <returns>The status. When the owner has agreed and the host still asks, it needs an administrator.</returns>
    private UpdateStatus Describe(UpdateJob job, UpdateRoute route)
    {
        var goesOn = _status.Value.State == UpdateState.Asking && route != UpdateRoute.Owner && (job.Wish & UpdateWish.Approve) != UpdateWish.None;
        return goesOn ? new(UpdateState.Waiting, job.Package.Version, string.Empty, []) : _status.Value;
    }

    /// <summary>Checks whether the owner of this host lets a version in.</summary>
    /// <param name="job">The version.</param>
    /// <returns>Whether they do.</returns>
    private bool IsAllowed(UpdateJob job) => owner.Current.Updates switch
    {
        UpdateChoice.Never => false,
        UpdateChoice.Ask => (job.Wish & UpdateWish.Approve) != UpdateWish.None,
        _ => true,
    };

    /// <summary>Checks whether this host wants a newer version, and which files it needs.</summary>
    /// <param name="package">The version.</param>
    /// <param name="wish">What the sender wants.</param>
    /// <param name="isOwner">Whether the sender is the owner of this host.</param>
    /// <param name="options">How the running program can be updated.</param>
    /// <returns>What this host needs or does.</returns>
    private UpdateStatus Accept(UpdatePackage package, UpdateWish wish, bool isOwner, UpdateSetup options)
    {
        var platform = RuntimeInformation.RuntimeIdentifier;
        if (owner.Current.Updates == UpdateChoice.Never)
        {
            return Publish(UpdateState.Refused, package.Version, "The owner of this host does not allow updates.");
        }

        if (options.Route == UpdateRoute.None)
        {
            return Publish(UpdateState.Refused, package.Version, $"The user who runs the node may not change {options.Program.Location}. Install the new version there by hand.");
        }

        if (package.FindFiles(platform, options.Program.HasApp).Length == 0)
        {
            return Publish(UpdateState.Refused, package.Version, $"This version does not exist for {platform}.");
        }

        if (FindFailure(package.Version) is { } failure && (wish & UpdateWish.Retry) == UpdateWish.None)
        {
            return Publish(UpdateState.Failed, package.Version, failure.Problem);
        }

        var needed = UpdateStage.FindChanged(package, platform, options.Program);
        var missing = Array.FindAll(needed, file => !files.Touch(file.Hash));
        if (missing.Length > 0)
        {
            return Publish(UpdateState.Receiving, package.Version, string.Empty) with { Missing = Array.ConvertAll(missing, static file => file.Hash) };
        }

        var job = new UpdateJob(package, needed);
        Encourage(job, wish, isOwner);
        _waitingSince = 0;
        Volatile.Write(ref _job, job);
        return Publish(UpdateState.Checking, package.Version, string.Empty);
    }

    /// <summary>Finds out whether a version has failed here before.</summary>
    /// <param name="version">The version.</param>
    /// <returns>The failure, or <see langword="null"/>.</returns>
    private UpdateFailure? FindFailure(string version)
    {
        // The service does not always know which version it could not read. Such a failure counts for a while.
        var limit = timeProvider.GetUtcNow() - _pause;
        return Array.Find(_failures, failure => failure.Version == version || (failure.Version.Length == 0 && failure.At > limit));
    }

    /// <summary>Tells the masters how far the update is.</summary>
    /// <param name="state">How far it is.</param>
    /// <param name="version">The version.</param>
    /// <param name="problem">What is wrong or what to do.</param>
    /// <returns>The status.</returns>
    private UpdateStatus Publish(UpdateState state, string version, string problem)
    {
        var status = new UpdateStatus(state, version, problem, []);
        var known = _status.Value;
        if ((known.State, known.Version, known.Problem) != (state, version, problem))
        {
            _status.Value = status;
        }

        return status;
    }

    /// <summary>Takes the next step with a version.</summary>
    /// <param name="job">The version.</param>
    /// <param name="options">How the running program can be updated.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when nothing can be done at the moment.</returns>
    private async Task AdvanceAsync(UpdateJob job, UpdateSetup options, CancellationToken cancellationToken)
    {
        var version = job.Package.Version;
        if (owner.Current.Updates == UpdateChoice.Never)
        {
            if (Interlocked.CompareExchange(ref _job, null, job) == job)
            {
                _ = Publish(UpdateState.Refused, version, "The owner of this host does not allow updates.");
            }

            return;
        }

        if (options.Route != UpdateRoute.Owner && options.Program.IsOnTrial)
        {
            _ = Publish(UpdateState.Waiting, version, "The host still checks the version it has just installed.");
            return;
        }

        if (!job.IsChecked)
        {
            if (timeProvider.GetUtcNow() < job.NotBefore)
            {
                return;
            }

            _ = Publish(UpdateState.Checking, version, string.Empty);
            var problem = await CheckAsync(job, options, cancellationToken).ConfigureAwait(false);
            if (problem.Length > 0)
            {
                Reject(job, problem, options.Program);
                return;
            }

            job.IsChecked = true;
        }

        if (!IsAllowed(job))
        {
            _ = Publish(UpdateState.Asking, version, "The owner of this host has to agree.");
            return;
        }

        if (options.Route == UpdateRoute.Owner)
        {
            // The files are ready. The rest needs the rights of an administrator.
            _ = Publish(UpdateState.Asking, version, "The owner of this host has to confirm it to Windows.");
            return;
        }

        _next = version;
        await RestartAsync(version, job.Wish, job.Package.List.Protocol != ProtocolLimits.Version, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Puts a version next to the running one and tries it.</summary>
    /// <param name="job">The version.</param>
    /// <param name="options">How the running program can be updated.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>What is wrong, or an empty string.</returns>
    private async Task<string> CheckAsync(UpdateJob job, UpdateSetup options, CancellationToken cancellationToken)
    {
        try
        {
            await UpdateStage.WriteAsync(options.StagePath, job.Package, job.Files, Open, cancellationToken).ConfigureAwait(false);
            return await options.Rehearse(options.StagePath, home, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return $"The new version could not be prepared: {exception.Message}";
        }

        FileStream Open(string name) => files.Open(Array.Find(job.Files, file => file.Name == name)!.Hash);
    }

    /// <summary>Puts a version aside that does not work. A busy computer can be the reason, so it gets more than one chance.</summary>
    /// <param name="job">The version.</param>
    /// <param name="problem">What is wrong.</param>
    /// <param name="program">The program folder.</param>
    private void Reject(UpdateJob job, string problem, ProgramFolder program)
    {
        job.Attempts++;
        if (job.Attempts < MaxAttempts)
        {
            job.NotBefore = timeProvider.GetUtcNow() + _pause;
            Report($"{problem} The host tries it again in an hour.");
            return;
        }

        _failures = [.. Array.FindAll(_failures, failure => failure.Version != job.Package.Version), new(job.Package.Version, problem, timeProvider.GetUtcNow())];
        Report(problem);
        _ = Interlocked.CompareExchange(ref _job, null, job);
        if (setup!.Route == UpdateRoute.InPlace)
        {
            program.SaveFailure(job.Package.Version, problem);
        }

        void Report(string text)
        {
            // A master may have brought a newer version while this one was checked. That one goes on.
            if (Volatile.Read(ref _job) == job)
            {
                _ = Publish(UpdateState.Failed, job.Package.Version, text);
            }
        }
    }

    /// <summary>Asks the program to start again as soon as the host has time.</summary>
    /// <param name="version">The new version.</param>
    /// <param name="wish">What the masters and the owner want.</param>
    /// <param name="hasOtherProtocol">Whether the other hosts have to be updated as well before this one can talk to them again.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when the request is made, or the host has no time.</returns>
    private async Task RestartAsync(string version, UpdateWish wish, bool hasOtherProtocol, CancellationToken cancellationToken)
    {
        _waitingSince = _waitingSince == 0 ? timeProvider.GetTimestamp() : _waitingSince;
        var isNow = (wish & UpdateWish.Now) != UpdateWish.None;
        _isHolding = isNow || setup!.CanRestart();
        if (!_isHolding || !tryHold(new UpdateHold(isNow, hasOtherProtocol, timeProvider.GetElapsedTime(_waitingSince))))
        {
            _ = Publish(UpdateState.Waiting, version, string.Empty);
            return;
        }

        _ = Publish(UpdateState.Installing, version, string.Empty);
        await Task.Delay(_farewell, timeProvider, cancellationToken).ConfigureAwait(false);
        _ = _ready.TrySetResult();
    }
}
