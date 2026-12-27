// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Network;

namespace AgentGrid.Tests.Fakes;

/// <summary>Is a private network that is installed and connected without changing the computer.</summary>
internal sealed class FakeTailnet : ITailnet
{
    /// <summary>The name of the computer in the network.</summary>
    internal const string Name = "studio.example.ts.net";

    /// <summary>The address of the computer in the network.</summary>
    internal const string Address = "100.101.102.103";

    /// <summary>How far the network is.</summary>
    private TailnetState _state;

    /// <summary>Gets the sign-in page.</summary>
    public static Uri Link { get; } = new("https://login.example.org/a/1");

    /// <summary>Gets the name of this computer in the network.</summary>
    public string OwnName { get; init; } = Name;

    /// <summary>Gets the address of this computer in the network.</summary>
    public string OwnAddress { get; init; } = Address;

    /// <inheritdoc/>
    public bool CanInstall => true;

    /// <inheritdoc/>
    public bool CanConnect => true;

    /// <summary>Gets the simulated user's completion of the sign-in page.</summary>
    internal Task SignIn { get; init; } = Task.CompletedTask;

    /// <inheritdoc/>
    public Task<TailnetStatus> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new TailnetStatus(_state, OwnName, OwnAddress, default));
    }

    /// <inheritdoc/>
    public Task InstallAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _state = TailnetState.Disconnected;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public async Task ConnectAsync(Action<Uri> showLink, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        showLink(Link);
        await SignIn.WaitAsync(cancellationToken).ConfigureAwait(false);
        _state = TailnetState.Connected;
    }
}
