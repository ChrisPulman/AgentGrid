// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;
using AgentGrid.Core.Wire;

namespace AgentGrid.App.ViewModels;

/// <summary>Finds the computers with AgentGrid in the local network and adds them with a short code.</summary>
/// <param name="search">Looks for them, or <see langword="null"/> when this program does not.</param>
/// <param name="describe">Says what is known about a computer, an empty text when it is new, or <see langword="null"/> for this one.</param>
/// <param name="pair">Adds a computer with a short code and says how it went. The second value says whether it was added.</param>
internal sealed class NearbyViewModel(INodeSearch? search, Func<Neighbor, string?> describe, Func<Neighbor, string, Task<(string Message, bool IsDone)>> pair) : ViewModel
{
    /// <summary>What to look at when nobody answers.</summary>
    private const string Nobody =
        "No other computer with AgentGrid answered. On the other one, start AgentGrid and turn on Other computers may connect. "
        + "Its firewall must let AgentGrid in, and both computers must be in the same network.";

    /// <summary>Gets the computers.</summary>
    public ObservableCollection<NeighborViewModel> Items { get; } = [];

    /// <summary>Gets a value indicating whether this program can look for computers.</summary>
    public bool CanSearch => search is not null;

    /// <summary>Gets a value indicating whether the search is going on.</summary>
    public bool IsSearching { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether a computer is being added.</summary>
    public bool IsPairing { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); }

    /// <summary>Gets what happened.</summary>
    public string Message { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the code that the chosen computer shows.</summary>
    public string Code { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the computer that is being added, or <see langword="null"/>.</summary>
    public NeighborViewModel? Chosen
    {
        get;
        private set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(HasChosen));
            Raise(nameof(Request));
        }
    }

    /// <summary>Gets a value indicating whether a code is asked for.</summary>
    public bool HasChosen => Chosen is { Neighbor.TakesShortCodes: true };

    /// <summary>Gets what to do for the chosen computer.</summary>
    public string Request => Chosen is { } chosen
        ? $"Type the short code of {chosen.Name}. It shows one under Settings, This computer, Create pairing code, or with agentgrid-node pair."
        : string.Empty;

    /// <summary>Looks for computers.</summary>
    /// <returns>A task that ends with the search.</returns>
    internal async Task SearchAsync()
    {
        if (search is null || IsSearching)
        {
            return;
        }

        (IsSearching, Message, Chosen) = (true, "Asking the computers in your network…", null);
        try
        {
            var found = await search.ListAsync(ProtocolLimits.DefaultPort, CancellationToken.None);
            Array.Sort(found, static (left, right) => string.CompareOrdinal(left.Name + left.Address, right.Name + right.Address));
            Items.Clear();
            foreach (var neighbor in found)
            {
                var state = describe(neighbor);
                if (state is null)
                {
                    continue;
                }

                Items.Add(new(neighbor, state));
            }

            Message = Items.Count == 0 ? Nobody : string.Empty;
        }
        finally
        {
            IsSearching = false;
        }
    }

    /// <summary>Asks for the code of a computer.</summary>
    /// <param name="item">The computer.</param>
    internal void Choose(NeighborViewModel item)
    {
        (Chosen, Code) = (item, string.Empty);
        Message = item.Neighbor.TakesShortCodes ? string.Empty : "That computer has an older version of AgentGrid. Add it with its long pairing code.";
    }

    /// <summary>Adds the chosen computer.</summary>
    /// <returns>A task that ends when it is added or has refused.</returns>
    internal async Task PairAsync()
    {
        if (IsPairing || Chosen is not { } chosen)
        {
            return;
        }

        if (ShortCode.Read(Code) is not { Length: > 0 } code)
        {
            Message = "This is not a short code. It has eight letters and numbers, such as K7QP-4M2X.";
            return;
        }

        (IsPairing, Message) = (true, "Pairing…");
        try
        {
            (Message, var isDone) = await pair(chosen.Neighbor, code);
            if (isDone)
            {
                Items[Items.IndexOf(chosen)] = new(chosen.Neighbor, "Added");
                (Chosen, Code) = (null, string.Empty);
            }
        }
        finally
        {
            IsPairing = false;
        }
    }
}
