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
internal sealed class LocalMastersViewModel(string folder) : ViewModel
{
    /// <summary>The files of the node.</summary>
    private readonly NodeStore _store = new(folder);

    /// <summary>Gets the masters.</summary>
    public ObservableCollection<TrustedMasterViewModel> Items { get; } = [];

    /// <summary>Gets the pairing code.</summary>
    public string Code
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
    internal void Load()
    {
        Items.Clear();
        foreach (var master in _store.LoadMasters())
        {
            Items.Add(new(master, this));
        }

        (Code, Message) = (string.Empty, string.Empty);
    }

    /// <summary>Creates a pairing code.</summary>
    internal void CreateCode()
    {
        Code = NodeHost.CreateTicket(folder, string.Empty).ToString();
        Message = _store.LoadSettings().Address == NodeSettings.LoopbackAddress
            ? "Only this computer can connect now. Turn on \"Other computers may connect\", save, and start AgentGrid or its service again."
            : "The code works once, for 10 minutes.";
    }

    /// <summary>Stops a master from using this computer.</summary>
    /// <param name="master">The master.</param>
    internal void Revoke(TrustedMaster master)
    {
        _store.SaveMasters(Array.FindAll(_store.LoadMasters(), item => item != master));
        Load();
    }
}
