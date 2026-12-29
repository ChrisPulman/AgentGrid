// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Teams;

namespace AgentGrid.App.ViewModels;

/// <summary>Owns Teams access for the lifetime of the Master.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Optional session configuration.</summary>
    private TeamsViewModel? _teams;

    /// <summary>Gets Teams setup for the current Master session.</summary>
    internal TeamsViewModel Teams => _teams ??= new((ITeamsHost)this);

    /// <summary>Stops Teams access during Master shutdown.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void DisposeTeams() => _teams?.Dispose();
}
