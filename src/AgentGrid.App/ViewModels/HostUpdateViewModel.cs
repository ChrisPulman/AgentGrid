// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Client;
using AgentGrid.Core.Updates;

namespace AgentGrid.App.ViewModels;

/// <summary>Brings the version of this program to a host and shows how far that is.</summary>
/// <param name="link">The host.</param>
/// <param name="ask">Sends the version to the host when it is its turn.</param>
internal sealed class HostUpdateViewModel(NodeLink link, Action<HostUpdateViewModel, UpdateWish> ask) : ViewModel, IDisposable
{
    /// <summary>The value of a full bar.</summary>
    private const double Full = 100;

    /// <summary>Ends when the host is taken off the grid.</summary>
    private readonly CancellationTokenSource _gone = new();

    /// <summary>The version of the host as people read it.</summary>
    private string _version = string.Empty;

    /// <summary>The version that this program can send, or an empty string.</summary>
    private string _offered = string.Empty;

    /// <summary>Whether this program is updating the host at the moment.</summary>
    private bool _isBusy;

    /// <summary>Gets a value indicating whether the host is connected and has an older version than this program can send.</summary>
    public bool IsOutdated { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the version of the host knows nothing about updates.</summary>
    public bool IsUnable { get; private set; }

    /// <summary>Gets or sets a value indicating whether the host leads tasks. The hosts that only help are updated first, because a leader needs them.</summary>
    public bool IsLeading { get; set; }

    /// <summary>Gets how far the update is, as the host says.</summary>
    public UpdateStatus Status { get; private set => Set(ref field, value); } = UpdateStatus.None;

    /// <summary>Gets how far the update is in words, or an empty string when there is nothing to say.</summary>
    public string Text { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets a value indicating whether files are on their way.</summary>
    public bool IsSending { get; private set => Set(ref field, value); }

    /// <summary>Gets how much of the files is sent, in percent.</summary>
    public double Progress { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the user can start the update.</summary>
    public bool CanStart { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the user can end the wait for the agents.</summary>
    public bool CanHurry { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the user can try the update again.</summary>
    public bool CanRetry { get; private set => Set(ref field, value); }

    /// <inheritdoc/>
    public void Dispose()
    {
        _gone.Cancel();
        _gone.Dispose();
    }

    /// <summary>Starts the update.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Start() => ask(this, UpdateWish.None);

    /// <summary>Tries the update again.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Retry() => ask(this, UpdateWish.Retry);

    /// <summary>Lets the host stop its agents for the update.</summary>
    /// <returns>A task that ends when the host has answered.</returns>
    internal async Task HurryAsync()
    {
        CanHurry = false;
        _ = await OfferAsync(UpdateWish.Now);
    }

    /// <summary>Asks the host to go on with the version that it has already.</summary>
    /// <param name="wish">What to do.</param>
    /// <returns>What the host does, or <see langword="null"/> when it does not answer.</returns>
    internal async Task<UpdateStatus?> OfferAsync(UpdateWish wish)
    {
        try
        {
            var status = await UpdateSender.OfferAsync(link, new(wish, []), _gone.Token);
            ShowStatus(status);
            return status;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or OperationCanceledException)
        {
            ShowProblem(exception.Message);
            return null;
        }
    }

    /// <summary>Compares the host with the version of this program after each connection.</summary>
    /// <param name="version">The version of the host.</param>
    /// <param name="offered">The version that can be sent, or an empty string.</param>
    internal void Compare(string version, string offered)
    {
        (_version, _offered) = (ProgramVersion.Shorten(version), offered);
        IsUnable = false;
        IsOutdated = ReleaseVersion.IsNewer(offered, version);
        ShowStatus(Status);
    }

    /// <summary>Notes that the connection is gone.</summary>
    internal void Disconnect()
    {
        (IsOutdated, CanStart, CanHurry, CanRetry) = (false, false, false, false);
        if (Status.State != UpdateState.Installing)
        {
            Text = string.Empty;
        }
    }

    /// <summary>Shows that another host is updated first.</summary>
    internal void ShowTurn()
    {
        (CanStart, CanRetry) = (false, false);
        Text = $"AgentGrid {_offered} follows as soon as another computer has its update.";
    }

    /// <summary>Sends the version to the host.</summary>
    /// <param name="library">The files.</param>
    /// <param name="wish">What the user wants.</param>
    /// <param name="cancellationToken">Stops the transfer.</param>
    /// <returns>Whether the host needs nothing more. It can be asked again later when it has not answered, and when it refuses, because its owner may change their mind.</returns>
    internal async Task<bool> SendAsync(UpdateLibrary library, UpdateWish wish, CancellationToken cancellationToken)
    {
        if (_gone.IsCancellationRequested)
        {
            return true;
        }

        using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _gone.Token);
        (_isBusy, CanStart, CanRetry) = (true, false, false);
        Text = $"Getting AgentGrid {library.Version} ready for this computer…";
        var progress = new Progress<double>(ShowProgress);
        try
        {
            var status = await UpdateSender.SendAsync(link, new(wish, library.Package.Content), library.Package, library.OpenAsync, Report, ending.Token);
            (_isBusy, IsSending) = (false, false);
            ShowAnswer(status);
            return status.State != UpdateState.Refused;
        }
        catch (InvalidOperationException exception) when (exception.Message == HostCalls.UnknownCall)
        {
            (_isBusy, IsSending, IsUnable) = (false, false, true);
            ShowProblem($"AgentGrid {_version} cannot be updated from here yet. Install AgentGrid {library.Version} on that computer once. It gets every later version by itself.");
            return true;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException)
        {
            (_isBusy, IsSending) = (false, false);
            ShowProblem($"AgentGrid {library.Version} was not sent. {(exception is OperationCanceledException ? "It took too long." : exception.Message)}");
            return ending.IsCancellationRequested;
        }

        void Report(long sent, long total) => ((IProgress<double>)progress).Report(total == 0 ? Full : Math.Floor(Full * sent / total));
    }

    /// <summary>Shows how far the update is.</summary>
    /// <param name="status">What the host says.</param>
    internal void ShowStatus(UpdateStatus status)
    {
        Status = status;
        if (_isBusy || IsSending)
        {
            return;
        }

        var version = ProgramVersion.Shorten(status.Version);
        CanStart = IsOutdated && status.State is UpdateState.None or UpdateState.Receiving;
        CanHurry = status.State == UpdateState.Waiting;
        CanRetry = IsOutdated && status.State is UpdateState.Failed or UpdateState.Refused;
        Text = status.State switch
        {
            UpdateState.None => IsOutdated ? $"AgentGrid {_offered} is available for this computer." : string.Empty,
            UpdateState.Receiving => $"The computer waits for the files of AgentGrid {version}.",
            UpdateState.Checking => $"The computer tries AgentGrid {version}.",
            UpdateState.Waiting when status.Problem.Length > 0 => status.Problem,
            UpdateState.Waiting => $"The computer changes to AgentGrid {version} when no agent works on it.",
            UpdateState.Asking => $"AgentGrid {version} is ready. {status.Problem}",
            UpdateState.Installing => $"The computer changes to AgentGrid {version}.",
            UpdateState.Failed => $"AgentGrid {version} did not work on this computer, so it keeps {_version}. {status.Problem}",
            _ => status.Problem,
        };
    }

    /// <summary>Shows the answer to an offer. How the host goes on follows in messages of its own, which may already be here.</summary>
    /// <param name="status">The answer.</param>
    private void ShowAnswer(UpdateStatus status)
    {
        var isLast = status.State is UpdateState.None or UpdateState.Failed or UpdateState.Refused;
        IsOutdated = IsOutdated && status.State != UpdateState.None;
        ShowStatus(isLast || Status.State == UpdateState.Receiving ? status : Status);
    }

    /// <summary>Shows how much is sent.</summary>
    /// <param name="percent">The percentage.</param>
    private void ShowProgress(double percent)
    {
        if (percent >= Full)
        {
            IsSending = false;
            return;
        }

        (IsSending, Progress) = (true, percent);
        Text = $"Sending AgentGrid {_offered}, {percent.ToString("0", CultureInfo.CurrentCulture)}%";
    }

    /// <summary>Shows why the update does not go on.</summary>
    /// <param name="problem">The reason.</param>
    private void ShowProblem(string problem)
    {
        (CanRetry, CanHurry) = (IsOutdated && !IsUnable, false);
        Text = problem;
    }
}
