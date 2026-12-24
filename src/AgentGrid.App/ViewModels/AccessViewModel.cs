// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;

namespace AgentGrid.App.ViewModels;

/// <summary>Tells the user when other computers cannot reach this one, and opens the firewall with the user's permission.</summary>
/// <param name="access">Asks the firewall.</param>
/// <param name="folder">The folder of this computer's node.</param>
/// <param name="isEmbedded">Whether the node runs inside this program.</param>
internal sealed class AccessViewModel(INetworkAccess access, string folder, bool isEmbedded) : ViewModel
{
    /// <summary>What the firewall does.</summary>
    private FirewallStatus _status = FirewallStatus.Open;

    /// <summary>Gets what keeps other computers away, or an empty string.</summary>
    public string Advice => _status.Advice;

    /// <summary>Gets a value indicating whether something keeps other computers away.</summary>
    public bool IsBlocked => Advice.Length > 0;

    /// <summary>Gets a value indicating whether AgentGrid can open the firewall.</summary>
    public bool CanOpen => _status.CanOpen;

    /// <summary>Gets a value indicating whether nothing is being changed.</summary>
    public bool IsReady { get; private set => Set(ref field, value); } = true;

    /// <summary>Gets what happened, or what else is wrong.</summary>
    public string Message
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Asks the firewall again.</summary>
    /// <returns>A task that ends when the answer is shown.</returns>
    internal async Task CheckAsync()
    {
        Message = string.Empty;
        await ReadAsync();
    }

    /// <summary>Checks whether a pairing code of this computer can be used now.</summary>
    /// <returns>A task that ends when a problem is shown.</returns>
    internal async Task CheckCodeAsync()
    {
        await CheckAsync();
        Message = await access.CheckNodeAsync(folder);
    }

    /// <summary>Opens the firewall. The operating system asks the user first.</summary>
    /// <returns>A task that ends when the user has answered.</returns>
    internal async Task OpenAsync()
    {
        (IsReady, Message) = (false, "Windows asks for your permission…");
        try
        {
            var answer = await access.OpenAsync(LoadSettings().Port, _status.IsPublic);
            await ReadAsync();
            Message = IsBlocked || _status.State != FirewallState.Open ? answer : "The firewall lets other computers connect to this one now.";
        }
        finally
        {
            IsReady = true;
        }
    }

    /// <summary>Reads the settings of the node.</summary>
    /// <returns>The settings.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private NodeSettings LoadSettings() => new NodeStore(folder).LoadSettings();

    /// <summary>Asks the firewall, when other computers may connect at all.</summary>
    /// <returns>A task that ends when the answer is shown.</returns>
    private async Task ReadAsync()
    {
        var settings = LoadSettings();
        _status = settings.IsShared ? await access.ReadAsync(settings, isEmbedded) : FirewallStatus.Open;
        Raise(nameof(Advice));
        Raise(nameof(IsBlocked));
        Raise(nameof(CanOpen));
    }
}
