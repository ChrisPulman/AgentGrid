// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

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

    /// <inheritdoc/>
    public bool CanInstall => true;

    /// <inheritdoc/>
    public bool CanConnect => true;

    /// <inheritdoc/>
    public Task<TailnetStatus> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new TailnetStatus(_state, Name, Address, default));
    }

    /// <inheritdoc/>
    public Task InstallAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _state = TailnetState.Disconnected;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task ConnectAsync(Action<Uri> showLink, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        showLink(Link);
        _state = TailnetState.Connected;
        return Task.CompletedTask;
    }
}
