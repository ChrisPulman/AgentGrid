// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;

namespace AgentGrid.App.ViewModels;

/// <summary>Holds the settings view: which page is shown, every node of the grid, and this computer's own settings.</summary>
internal sealed class SettingsViewModel : ViewModel
{
    /// <summary>The page with the hosts.</summary>
    private const int HostsPage = 2;

    /// <summary>The page with the nodes.</summary>
    private const int NodesPage = 3;

    /// <summary>Initializes a new instance of the <see cref="SettingsViewModel"/> class.</summary>
    /// <param name="local">This computer's node, or <see langword="null"/> when it has none.</param>
    public SettingsViewModel(LocalNode? local)
    {
        Connect = new(local?.Tailnet ?? new Tailscale(), local?.Folder ?? string.Empty, () => Local?.Load());
        if (local is null)
        {
            return;
        }

        var store = new NodeStore(local.Folder);
        Local = new(store);
        Agents = new(store, local.LoadRegistry);
        Masters = new(local.Folder);
        Startup = new(local.Startup, local.IsEmbedded);
        Place = local.IsEmbedded
            ? $"This computer's node runs inside AgentGrid and stops with it. Turn on Run the node on start-up under This computer to keep it running.\nFiles: {AgentGridPaths.Home}"
            : $"This computer's node runs as a program of its own.\nFiles: {AgentGridPaths.Home}";
    }

    /// <summary>Gets the version of AgentGrid.</summary>
    public static string Version { get; } = $"AgentGrid {typeof(SettingsViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]}";

    /// <summary>Gets where the node runs and where the files are.</summary>
    public string Place { get; } = $"Files: {AgentGridPaths.Home}";

    /// <summary>Gets this computer's settings.</summary>
    public LocalNodeViewModel? Local { get; }

    /// <summary>Gets this computer's agents.</summary>
    public LocalAgentsViewModel? Agents { get; }

    /// <summary>Gets the masters that may use this computer.</summary>
    public LocalMastersViewModel? Masters { get; }

    /// <summary>Gets or sets the known agents this computer does not have.</summary>
    public MissingAgentsViewModel? Missing { get; set; }

    /// <summary>Gets what starts with this computer.</summary>
    public StartupViewModel? Startup { get; }

    /// <summary>Gets the steps that connect two computers.</summary>
    public ConnectViewModel Connect { get; }

    /// <summary>Gets a value indicating whether this computer has a node.</summary>
    public bool HasLocal => Local is not null;

    /// <summary>Gets every node of the grid.</summary>
    public ObservableCollection<NodeViewModel> Nodes { get; } = [];

    /// <summary>Gets a value indicating whether there are nodes that never lead.</summary>
    public bool HasOthers
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    }

    /// <summary>Gets a value indicating whether the settings are shown.</summary>
    public bool IsOpen
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    }

    /// <summary>Gets or sets the page that is shown.</summary>
    public int Page
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => Set(ref field, value);
    }

    /// <summary>Gets or sets the node whose settings are shown.</summary>
    public NodeViewModel? Node
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(HasNode));
            }
        }
    }

    /// <summary>Gets a value indicating whether a node is chosen.</summary>
    public bool HasNode => Node is not null;

    /// <summary>Shows the settings.</summary>
    internal void Open()
    {
        Local?.Load();
        Agents?.Load();
        Masters?.Load();
        _ = Startup?.LoadAsync();
        IsOpen = true;
    }

    /// <summary>Shows the hosts.</summary>
    internal void ShowHosts()
    {
        Page = HostsPage;
        Open();
    }

    /// <summary>Shows a node.</summary>
    /// <param name="node">The node.</param>
    internal void Show(NodeViewModel node)
    {
        Node = node;
        Page = NodesPage;
        Open();
    }

    /// <summary>Goes back to the tasks.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Close() => IsOpen = false;

    /// <summary>Changes the list of nodes when it is different.</summary>
    /// <param name="nodes">The nodes.</param>
    internal void SetNodes(List<NodeViewModel> nodes)
    {
        HasOthers = nodes.Exists(static node => !node.IsOrchestrator);
        if (Nodes.SequenceEqual(nodes))
        {
            return;
        }

        var chosen = Node;
        Nodes.Clear();
        foreach (var node in nodes)
        {
            Nodes.Add(node);
        }

        var first = nodes.Count > 0 ? nodes[0] : null;
        Node = chosen is not null && nodes.Contains(chosen) ? chosen : first;
    }
}
