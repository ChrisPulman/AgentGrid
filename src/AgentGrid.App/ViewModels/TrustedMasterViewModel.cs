// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Settings;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a master that may use this computer.</summary>
/// <param name="master">The master.</param>
/// <param name="owner">The list.</param>
/// <param name="status">The current connection status.</param>
internal sealed class TrustedMasterViewModel(TrustedMaster master, LocalMastersViewModel owner, string status) : ViewModel
{
    /// <summary>Gets its name.</summary>
    public string Name => master.Name;

    /// <summary>Gets when it was paired.</summary>
    public string Detail => $"Paired {master.PairedAt.ToLocalTime():g}";

    /// <summary>Gets a non-secret identifier that distinguishes devices with the same name.</summary>
    public string DeviceId { get; } = $"Device ID · {Secrets.DeviceId(master.TokenHash)}";

    /// <summary>Gets the latest observed connection and transport.</summary>
    public string Status { get; } = status;

    /// <summary>Stops it from using this computer.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Revoke() => owner.Revoke(master);
}
