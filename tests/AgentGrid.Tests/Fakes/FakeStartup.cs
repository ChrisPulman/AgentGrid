// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;

namespace AgentGrid.Tests.Fakes;

/// <summary>Remembers what should start with the computer without changing the computer.</summary>
internal sealed class FakeStartup : IStartup
{
    /// <summary>What it says after a change.</summary>
    internal const string Answer = "The node starts with this computer.";

    /// <summary>What it says after a change of the rights.</summary>
    internal const string RightsAnswer = "Agents have other rights now.";

    /// <summary>Whether agents have the rights of an administrator.</summary>
    private bool _hasRights;

    /// <summary>Whether to stay in the service session.</summary>
    private bool _headless;

    /// <summary>Whether the node starts.</summary>
    private bool _isNodeOn;

    /// <inheritdoc/>
    public bool OpensAtSignIn { get; set; }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<bool> IsNodeOnAsync() => Task.FromResult(_isNodeOn);

    /// <inheritdoc/>
    public Task<string> SetNodeAsync(bool isOn)
    {
        _isNodeOn = isOn;
        _hasRights &= isOn;
        _headless &= isOn;
        return Task.FromResult(Answer);
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<bool> HasRightsAsync() => Task.FromResult(_hasRights);

    /// <inheritdoc/>
    public Task<string> SetRightsAsync(bool isOn)
    {
        _hasRights = isOn;
        return Task.FromResult(RightsAnswer);
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<bool> IsHeadlessAsync() => Task.FromResult(_headless);

    /// <inheritdoc/>
    public Task<string> SetHeadlessAsync(bool isOn)
    {
        _headless = isOn;
        return Task.FromResult(Answer);
    }
}
