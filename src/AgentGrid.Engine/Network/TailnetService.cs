// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Network;

/// <summary>Sets up the private network of this host for a master, so that the host is reached from everywhere. The owner decides whether masters may.</summary>
/// <param name="tailnet">The network.</param>
/// <param name="owner">The owner's settings.</param>
internal sealed class TailnetService(ITailnet tailnet, OwnerSettings owner) : IDisposable
{
    /// <summary>How long a master waits for the sign-in page.</summary>
    private static readonly TimeSpan LinkTime = TimeSpan.FromSeconds(20);

    /// <summary>How long the user has for the sign-in.</summary>
    private static readonly TimeSpan SignInTime = TimeSpan.FromMinutes(15);

    /// <summary>Stops the sign-in when the host stops.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Guards the sign-in.</summary>
    private readonly Lock _gate = new();

    /// <summary>The sign-in.</summary>
    private Task _signIn = Task.CompletedTask;

    /// <summary>Ends when the page of the sign-in is known, or nobody needs it.</summary>
    private volatile TaskCompletionSource _hasLink = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The page to sign in on.</summary>
    private volatile string _link = string.Empty;

    /// <summary>Why the last sign-in did not work.</summary>
    private volatile string _problem = string.Empty;

    /// <inheritdoc/>
    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }

    /// <summary>Does what a master wants.</summary>
    /// <param name="wish">What it wants.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>How far the network is then.</returns>
    /// <exception cref="InvalidOperationException">The owner does not allow it.</exception>
    internal async Task<TailnetReport> AnswerAsync(TailnetWish wish, CancellationToken cancellationToken)
    {
        if (wish != TailnetWish.Read && !owner.Current.AllowsInstalls)
        {
            throw new InvalidOperationException("The owner of this computer does not let masters install or set up anything. Run agentgrid-node network there.");
        }

        if (wish == TailnetWish.Install)
        {
            await tailnet.InstallAsync(cancellationToken).ConfigureAwait(false);
        }
        else if (wish == TailnetWish.Connect)
        {
            await StartSignIn().WaitAsync(LinkTime, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        var status = await tailnet.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new(status.State, status.Name, status.Address, status.ExpiresAt)
        {
            CanInstall = tailnet.CanInstall,
            CanConnect = tailnet.CanConnect,
            IsOpen = owner.Current.Address == NodeSettings.AnyAddress,
            IsWaiting = !_signIn.IsCompleted,
            Link = _link,
            Problem = _problem,
        };
    }

    /// <summary>Starts the sign-in unless it is going on.</summary>
    /// <returns>A task that ends when the page is known, or nobody needs it.</returns>
    private Task StartSignIn()
    {
        Task ready;
        lock (_gate)
        {
            if (_signIn.IsCompleted)
            {
                (_link, _problem) = (string.Empty, string.Empty);
                _hasLink = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _signIn = Task.Run(SignInAsync);
            }

            ready = _hasLink.Task;
        }

        return ready;
    }

    /// <summary>Connects this host.</summary>
    /// <returns>A task that ends when the user has signed in, or not in time.</returns>
    private async Task SignInAsync()
    {
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            deadline.CancelAfter(SignInTime);
            await tailnet.ConnectAsync(ShowLink, deadline.Token).ConfigureAwait(false);
        }
        catch (IOException exception)
        {
            _problem = exception.Message;
        }
        catch (OperationCanceledException)
        {
            _problem = "Nobody signed in, so the attempt has ended.";
        }
        finally
        {
            _link = string.Empty;
            _ = _hasLink.TrySetResult();
        }
    }

    /// <summary>Remembers the page of the sign-in.</summary>
    /// <param name="link">The page.</param>
    private void ShowLink(Uri link)
    {
        _link = link.ToString();
        _ = _hasLink.TrySetResult();
    }
}
