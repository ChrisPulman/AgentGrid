// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;

namespace AgentGrid.App.ViewModels;

/// <summary>Lets other masters use this computer, and stops them.</summary>
/// <param name="folder">The node's folder.</param>
/// <param name="access">Knows whether other computers can reach this one.</param>
internal sealed class LocalMastersViewModel(string folder, AccessViewModel access) : ViewModel
{
    /// <summary>The files of the node.</summary>
    private readonly NodeStore _store = new(folder);

    /// <summary>Gets the masters.</summary>
    public ObservableCollection<TrustedMasterViewModel> Items { get; } = [];

    /// <summary>Gets a value indicating whether no other master is trusted.</summary>
    public bool IsEmpty => Items.Count == 0;

    /// <summary>Gets the pairing code.</summary>
    public string Code
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Gets the short form of the code.</summary>
    public string ShortCode
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Gets how the code can be used.</summary>
    public string Message
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Lists the masters.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Load() => Refresh();

    /// <summary>Refreshes trusted devices and their current connection status.</summary>
    internal void Refresh()
    {
        Items.Clear();
        foreach (var master in _store.LoadMasters())
        {
            Items.Add(new(master, this, DevicePresence.Read(folder, master.TokenHash)));
        }

        Raise(nameof(IsEmpty));
    }

    /// <summary>Creates a pairing code.</summary>
    /// <returns>A task that ends when it is known whether the code can be used.</returns>
    internal async Task CreateCodeAsync()
    {
        var ticket = NodeHost.CreateTicket(folder, string.Empty);
        (Code, ShortCode) = (ticket.ToString(), ticket.ShortCode);
        if (!_store.LoadSettings().IsShared)
        {
            Message = "Only this computer can connect now. Turn on \"Other computers may connect\" and save.";
            return;
        }

        Message = "The code works once, for 10 minutes.";
        await access.CheckCodeAsync();
        if (access.Message.Length > 0)
        {
            Message = access.Message;
        }
        else if (access.IsBlocked)
        {
            Message = "The code works once, for 10 minutes, but other computers may not get through. See \"Other computers may connect\" above.";
        }
    }

    /// <summary>Stops a master from using this computer.</summary>
    /// <param name="master">The master.</param>
    internal void Revoke(TrustedMaster master)
    {
        _store.SaveMasters(Array.FindAll(_store.LoadMasters(), item => item != master));
        Refresh();
    }
}
