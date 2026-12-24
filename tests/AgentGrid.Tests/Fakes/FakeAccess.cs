// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Tests.Fakes;

/// <summary>Is a firewall that is opened without changing the computer.</summary>
internal sealed class FakeAccess : INetworkAccess
{
    /// <summary>What it says when the user has refused.</summary>
    internal const string Refusal = "You did not allow it.";

    /// <summary>Gets or sets what the firewall does.</summary>
    public FirewallStatus Status { get; set; } = FirewallStatus.Open;

    /// <summary>Gets or sets a value indicating whether the user agrees.</summary>
    public bool IsAllowed { get; set; } = true;

    /// <summary>Gets or sets what is wrong with the node.</summary>
    public string Problem { get; set; } = string.Empty;

    /// <summary>Gets which port was opened, and whether that was for a network that is not trusted.</summary>
    public (int Port, bool IsPublic) Opened { get; private set; }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<FirewallStatus> ReadAsync(NodeSettings settings, bool isEmbedded) => Task.FromResult(Status);

    /// <inheritdoc/>
    public Task<string> OpenAsync(int port, bool isPublic)
    {
        Opened = (port, isPublic);
        Status = IsAllowed ? FirewallStatus.Open : Status;
        return Task.FromResult(IsAllowed ? "Opened." : Refusal);
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<string> CheckNodeAsync(string folder) => Task.FromResult(Problem);
}
