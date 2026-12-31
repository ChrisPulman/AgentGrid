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
    /// <summary>The page where agents are ranked.</summary>
    private const int OrchestratorsPage = 1;

    /// <summary>The page with the hosts.</summary>
    private const int HostsPage = 2;

    /// <summary>The page with the nodes.</summary>
    private const int NodesPage = 3;

    /// <summary>The page with this computer.</summary>
    private const int LocalPage = 4;

    /// <summary>The page with the scheduled tasks.</summary>
    private const int SchedulePage = 5;

    /// <summary>Initializes a new instance of the <see cref="SettingsViewModel"/> class.</summary>
    /// <param name="local">This computer's node, or <see langword="null"/> when it has none.</param>
    /// <param name="tailnet">The private network of this computer.</param>
    public SettingsViewModel(LocalNode? local, ITailnet tailnet)
    {
        Connect = new(tailnet, local?.Folder ?? string.Empty, OnShared);
        Cloud = new(tailnet) { ConfigureCodex = local is null ? null : ShowCodex };
        if (local is null)
        {
            return;
        }

        var store = new NodeStore(local.Folder);
        Access = new(local.Access, local.Folder, local.IsEmbedded);
        Local = new(store, CheckAccess);
        Agents = new(store, local.LoadRegistry);
        Cloud.Codex = new(store, Agents.Load);
        Masters = new(local.Folder, Access);
        Startup = new(local.Startup, local.IsEmbedded, CheckAccess);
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
    public MissingAgentsViewModel? Missing
    {
        get;
        set
        {
            field = value;
            if (value is not null && Agents is not null)
            {
                value.OnInstalled = Agents.Load;
            }
        }
    }

    /// <summary>Gets whether other computers can reach this one.</summary>
    public AccessViewModel? Access { get; }

    /// <summary>Gets what starts with this computer.</summary>
    public StartupViewModel? Startup { get; }

    /// <summary>Gets the steps that connect two computers.</summary>
    public ConnectViewModel Connect { get; }

    /// <summary>Gets the steps that add a computer in the cloud.</summary>
    public CloudSetupViewModel Cloud { get; }

    /// <summary>Gets the reason this profile could not start its local node.</summary>
    public string NodeProblem { get; internal set; } = string.Empty;

    /// <summary>Gets a value indicating whether local setup needs attention.</summary>
    public bool HasNodeProblem => NodeProblem.Length > 0;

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
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            // The folder of a node may have changed on the page of this computer, and its limits in the list of computers.
            if (value == NodesPage)
            {
                LoadFolder();
            }
            else if (value == LocalPage)
            {
                Local?.LoadLimits();
            }
        }
    }

    /// <summary>Gets or sets the node whose settings are shown.</summary>
    public NodeViewModel? Node
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(HasNode));
            LoadFolder();
        }
    }

    /// <summary>Gets a value indicating whether a node is chosen.</summary>
    public bool HasNode => Node is not null;

    /// <summary>Gets or sets what else to check when the settings are shown.</summary>
    internal Action OnOpened { get; set; } = static () => { };

    /// <summary>Offers local recovery steps without showing raw exceptions or credential paths.</summary>
    /// <param name="failure">The startup error.</param>
    /// <returns>Guidance for the current profile.</returns>
    internal static string DescribeNodeFailure(Exception failure) => failure switch
    {
        System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.AddressAlreadyInUse } =>
            "This computer’s node could not start. Its port is in use. Choose a different port for this profile with agentgrid-node listen 127.0.0.1 <port>, then restart AgentGrid.",
        System.Net.Sockets.SocketException =>
            "This computer’s node could not start. Check the configured network address and port, then restart AgentGrid.",
        System.Security.Cryptography.CryptographicException =>
            "Cannot load the local node certificate. Check folder and certificate store permissions, then restart AgentGrid. Keep the certificate to preserve pairings.",
        UnauthorizedAccessException =>
            "This computer’s node could not start. Check that your account can access the node profile, then restart AgentGrid.",
        _ => "This computer’s node could not start. Open Diagnostics and repair to check the node profile. You can still use other computers.",
    };

    /// <summary>Shows the settings.</summary>
    internal void Open()
    {
        OnOpened();
        Local?.Load();
        Agents?.Load();
        Masters?.Load();
        _ = Startup?.LoadAsync();
        IsOpen = true;
        CheckAccess();
        LoadFolder();
    }

    /// <summary>Goes directly to the first missing step without changing the user's agent selection.</summary>
    internal void SetUpLeader()
    {
        Page = (Nodes.Count, HasLocal) switch
        {
            (> 0, _) => OrchestratorsPage,
            (_, true) => LocalPage,
            _ => HostsPage,
        };
        Open();
    }

    /// <summary>Opens the appropriate setup page without reloading settings already being edited.</summary>
    internal void ShowNodeSetup() => Page = HasLocal ? LocalPage : HostsPage;

    /// <summary>Shows the hosts.</summary>
    internal void ShowHosts()
    {
        Page = HostsPage;
        Open();
    }

    /// <summary>Shows the scheduled tasks.</summary>
    internal void ShowSchedule()
    {
        Page = SchedulePage;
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

    /// <summary>Asks the host of the chosen node for the folder of its setup, when that can be seen.</summary>
    private void LoadFolder()
    {
        if (IsOpen && Node?.Folders is { } folders)
        {
            _ = folders.LoadAsync();
        }
    }

    /// <summary>Checks whether other computers can reach this one.</summary>
    private void CheckAccess() => _ = Access?.CheckAsync();

    /// <summary>Shows the existing local cloud job configuration without submitting an agent.</summary>
    private void ShowCodex()
    {
        Page = LocalPage;
        if (Agents is not null)
        {
            Agents.Kind = AgentGrid.Core.Contracts.AgentKind.Codex;
        }
    }

    /// <summary>Shows the settings that let another computer in, and checks whether it can come.</summary>
    private void OnShared()
    {
        Local?.Load();
        _ = Access?.CheckCodeAsync();
    }
}
