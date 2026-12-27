// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Network;

namespace AgentGrid.Tests.Fakes;

/// <summary>Is the private network of a computer in the cloud, which waits for its user first.</summary>
internal sealed class FakeCloudNetwork : ICloudNetwork
{
    /// <summary>The sign-in page.</summary>
    internal const string Link = "https://login.example.org/a/2";

    /// <summary>Gets or sets a value indicating whether the user has signed in.</summary>
    public bool IsSignedIn { get; set; }

    /// <summary>Gets the name of the computer in the network.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <inheritdoc/>
    public Task<(TailnetStatus Status, string Link)> ConnectAsync(string name, TextWriter output, CancellationToken cancellationToken)
    {
        Name = name;
        return Task.FromResult(IsSignedIn
            ? (new TailnetStatus(TailnetState.Connected, name, "127.0.0.1", default), string.Empty)
            : (new TailnetStatus(TailnetState.Disconnected, string.Empty, string.Empty, default), Link));
    }
}
