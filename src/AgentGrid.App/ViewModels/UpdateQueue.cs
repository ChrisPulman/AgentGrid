// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Core.Updates;

namespace AgentGrid.App.ViewModels;

/// <summary>Brings the version of this program to all hosts, one after the other, so that the line of this computer stays free for the work.</summary>
/// <param name="library">Loads the files of this version. There are none when this program does not come from a release.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class UpdateQueue(Task<UpdateLibrary?> library, TimeProvider timeProvider) : IDisposable
{
    /// <summary>How long to wait before a host that did not answer is asked again.</summary>
    private static readonly TimeSpan _pause = TimeSpan.FromMinutes(15);

    /// <summary>The hosts that wait.</summary>
    private readonly List<(HostUpdateViewModel Host, UpdateWish Wish, bool IsAsked)> _hosts = [];

    /// <summary>The hosts that are asked again after a while.</summary>
    private readonly HashSet<HostUpdateViewModel> _repeats = [];

    /// <summary>Stops the work.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Whether a host is being updated.</summary>
    private bool _isBusy;

    /// <summary>Gets or sets a value indicating whether hosts are updated without a question.</summary>
    public bool IsAutomatic { get; set; }

    /// <inheritdoc/>
    public void Dispose()
    {
        _hosts.Clear();
        _stop.Cancel();
        _stop.Dispose();
    }

    /// <summary>Looks at the version of a host that is connected, and updates it when it is older.</summary>
    /// <param name="host">The host.</param>
    /// <param name="version">Its version.</param>
    /// <returns>A task that ends when the host is up to date or waits for its turn.</returns>
    internal async Task CheckAsync(HostUpdateViewModel host, string version)
    {
        var source = await library;
        host.Compare(version, source?.Version ?? string.Empty);
        if (IsAutomatic && host.IsOutdated)
        {
            Add(host, UpdateWish.None, isAsked: false);
        }
    }

    /// <summary>Updates a host when it is its turn.</summary>
    /// <param name="host">The host.</param>
    /// <param name="wish">What the user wants.</param>
    /// <param name="isAsked">Whether the user has asked for this host. It stays in the line then when hosts are not updated without a question any more.</param>
    internal void Add(HostUpdateViewModel host, UpdateWish wish, bool isAsked)
    {
        var place = _hosts.FindIndex(item => item.Host == host);
        if (place >= 0)
        {
            _hosts[place] = (host, _hosts[place].Wish | wish, _hosts[place].IsAsked || isAsked);
        }
        else
        {
            _hosts.Add((host, wish, isAsked));
        }

        if (_isBusy)
        {
            host.ShowTurn();
            return;
        }

        _ = RunAsync();
    }

    /// <summary>Updates the hosts that wait.</summary>
    /// <returns>A task that ends when nobody waits any more.</returns>
    private async Task RunAsync()
    {
        _isBusy = true;
        try
        {
            while (_hosts.Count > 0 && await library is { } source)
            {
                // A leader gives work to the others, so they are ready first.
                var place = Math.Max(0, _hosts.FindIndex(static item => !item.Host.IsLeading));
                var (host, wish, isAsked) = _hosts[place];
                _hosts.RemoveAt(place);
                if (!isAsked && !IsAutomatic)
                {
                    host.ShowStatus(host.Status);
                    continue;
                }

                if (!await host.SendAsync(source, wish, _stop.Token) || host.Status.State == UpdateState.Refused)
                {
                    // The owner of a host that refuses may change their mind.
                    _ = RepeatAsync(host);
                }
            }
        }
        finally
        {
            _isBusy = false;
        }
    }

    /// <summary>Asks a host again after a while.</summary>
    /// <param name="host">The host.</param>
    /// <returns>A task that ends when the host waits for its turn again, or needs nothing any more.</returns>
    private async Task RepeatAsync(HostUpdateViewModel host)
    {
        if (!_repeats.Add(host))
        {
            return;
        }

        await Task.Delay(_pause, timeProvider, _stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        _ = _repeats.Remove(host);
        if (IsAutomatic && host is { IsOutdated: true, IsSending: false })
        {
            Add(host, UpdateWish.None, isAsked: false);
        }
    }
}
