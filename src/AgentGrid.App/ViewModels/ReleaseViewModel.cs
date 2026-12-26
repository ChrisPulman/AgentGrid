// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Core.Updates;

namespace AgentGrid.App.ViewModels;

/// <summary>Looks for new versions of AgentGrid and brings one to this computer when the user wants it.</summary>
/// <param name="own">This computer, or <see langword="null"/> when it has no node.</param>
/// <param name="tell">Tells the user about a version.</param>
internal sealed class ReleaseViewModel(HostUpdateViewModel? own, Action<Notice> tell) : ViewModel, IDisposable
{
    /// <summary>How long to wait after the start, so that the hosts are there first.</summary>
    private static readonly TimeSpan _start = TimeSpan.FromSeconds(10);

    /// <summary>How often to look.</summary>
    private static readonly TimeSpan _interval = TimeSpan.FromHours(6);

    /// <summary>How long a version may take to arrive.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromMinutes(30);

    /// <summary>Ends with the program.</summary>
    private readonly CancellationTokenSource _ending = new();

    /// <summary>The newer version, or an empty string.</summary>
    private string _version = string.Empty;

    /// <summary>Whether the user wants to hear about the version later.</summary>
    private bool _isLater;

    /// <summary>Gets the page of the newest release.</summary>
    public static Uri Page => ReleaseSource.Latest;

    /// <summary>Gets or sets what finds and loads versions, or <see langword="null"/> when there is no way to them.</summary>
    public ReleaseSource? Source { get; set; }

    /// <summary>Gets or sets a value indicating whether to look without being asked.</summary>
    public bool IsAutomatic { get; set; } = true;

    /// <summary>Gets a value indicating whether there is a newer version.</summary>
    public bool IsNewer => _version.Length > 0;

    /// <summary>Gets a value indicating whether the notice is shown.</summary>
    public bool IsShown => IsNewer && !_isLater;

    /// <summary>Gets the headline of the notice.</summary>
    public string Title => $"AgentGrid {_version} is available";

    /// <summary>Gets how far the update is, or what was found.</summary>
    public string Text { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets a value indicating whether the program is looking for a version or loading one.</summary>
    public bool IsBusy { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the user has to install the version by hand.</summary>
    public bool IsByHand { get; private set => Set(ref field, value); } = own is null;

    /// <inheritdoc/>
    public void Dispose()
    {
        _ending.Cancel();
        _ending.Dispose();
    }

    /// <summary>Looks for a version now and then.</summary>
    /// <param name="timeProvider">The clock.</param>
    /// <returns>A task that ends with the program.</returns>
    internal async Task WatchAsync(TimeProvider timeProvider)
    {
        var token = _ending.Token;
        await Task.Delay(_start, timeProvider, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        while (!token.IsCancellationRequested)
        {
            if (IsAutomatic && !IsBusy)
            {
                await CheckAsync();
            }

            await Task.Delay(_interval, timeProvider, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        }
    }

    /// <summary>Looks for a newer version.</summary>
    /// <returns>A task that ends when the answer is there.</returns>
    internal async Task CheckAsync()
    {
        if (Source is not { } source || IsBusy)
        {
            return;
        }

        (IsBusy, Text) = (true, "Looking for a new version…");
        try
        {
            var version = await source.FindLatestAsync(_ending.Token);
            Show(ReleaseVersion.IsNewer(version, ProgramVersion.Current) ? version : string.Empty);
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException)
        {
            Text = IsNewer ? string.Empty : exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Loads the new version, checks who signed it, and gives it to the node of this computer, which installs it.</summary>
    /// <returns>A task that ends when the node has it.</returns>
    internal async Task UpdateAsync()
    {
        if (Source is not { } source || own is null || IsBusy || !IsNewer)
        {
            return;
        }

        (IsBusy, IsByHand, Text) = (true, false, $"Loading AgentGrid {_version} from GitHub…");
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_ending.Token);
            limit.CancelAfter(_patience);
            var library = await source.LoadAsync(_version, limit.Token);
            own.Compare(ProgramVersion.Current, library.Version);
            Text = $"Checking AgentGrid {_version}…";
            _ = await own.SendAsync(library, UpdateWish.Approve | UpdateWish.Retry, limit.Token);
            Refresh();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException)
        {
            (IsByHand, Text) = (true, exception is OperationCanceledException ? "It took too long." : exception.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Hides the notice until the program starts again.</summary>
    internal void Postpone()
    {
        _isLater = true;
        Raise(nameof(IsShown));
    }

    /// <summary>Shows how far the node of this computer is with the version.</summary>
    internal void Refresh()
    {
        if (own is null || !IsNewer || own.Text.Length == 0)
        {
            return;
        }

        Text = own.Text;
        IsByHand = own.IsUnable || own.CanRetry;
    }

    /// <summary>Shows what was found.</summary>
    /// <param name="version">The newer version, or an empty string.</param>
    private void Show(string version)
    {
        Text = version.Length > 0 ? string.Empty : $"AgentGrid {ProgramVersion.Shorten(ProgramVersion.Current)} is the newest version.";
        if (version == _version)
        {
            return;
        }

        (_version, _isLater) = (version, false);
        Raise(nameof(IsNewer));
        Raise(nameof(IsShown));
        Raise(nameof(Title));
        if (IsNewer)
        {
            tell(new(Title, "Open AgentGrid to update it. The other computers follow by themselves.", static () => { }, IsUrgent: false));
        }
    }
}
