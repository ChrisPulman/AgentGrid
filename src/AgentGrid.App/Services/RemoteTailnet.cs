// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Network;

namespace AgentGrid.App.Services;

/// <summary>Sets up the private network of another computer over the connection to its node.</summary>
/// <param name="link">The connection.</param>
internal sealed class RemoteTailnet(NodeLink link) : ITailnet
{
    /// <summary>How often to look whether the user has signed in.</summary>
    private static readonly TimeSpan LookInterval = TimeSpan.FromSeconds(2);

    /// <summary>What the computer said last.</summary>
    private TailnetReport? _report;

    /// <inheritdoc/>
    public bool CanInstall => _report is { CanInstall: true };

    /// <inheritdoc/>
    public bool CanConnect => _report is { CanConnect: true };

    /// <summary>Gets a value indicating whether the node there accepts connections at every address.</summary>
    public bool IsOpen => _report is { IsOpen: true };

    /// <inheritdoc/>
    public async Task<TailnetStatus> ReadAsync(CancellationToken cancellationToken)
    {
        var report = await AskAsync(TailnetWish.Read, cancellationToken).ConfigureAwait(false);
        return new(report.State, report.Name, report.Address, report.ExpiresAt);
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task InstallAsync(CancellationToken cancellationToken) => AskAsync(TailnetWish.Install, cancellationToken);

    /// <inheritdoc/>
    public async Task ConnectAsync(Action<Uri> showLink, CancellationToken cancellationToken)
    {
        var shown = string.Empty;
        var report = await AskAsync(TailnetWish.Connect, cancellationToken).ConfigureAwait(false);
        using var timer = new PeriodicTimer(LookInterval);
        while (report.IsWaiting)
        {
            // The user opens this page here, so it must be a page and nothing else.
            if (report.Link != shown && Uri.TryCreate(report.Link, UriKind.Absolute, out var page) && page.Scheme == Uri.UriSchemeHttps)
            {
                shown = report.Link;
                showLink(page);
            }

            _ = await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false);
            report = await AskAsync(TailnetWish.Read, cancellationToken).ConfigureAwait(false);
        }

        if (report.Problem.Length > 0)
        {
            throw new IOException(report.Problem);
        }
    }

    /// <summary>Asks the computer.</summary>
    /// <param name="wish">What it should do.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>How far it is.</returns>
    /// <exception cref="IOException">It did not work.</exception>
    private async Task<TailnetReport> AskAsync(TailnetWish wish, CancellationToken cancellationToken)
    {
        try
        {
            return _report = await HostCalls.AskTailnetAsync(link, wish, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException exception)
        {
            var isOld = exception.Message == HostCalls.UnknownCall;
            throw new IOException(isOld ? "AgentGrid on that computer is too old for this. Update it first." : exception.Message, exception);
        }
    }
}
