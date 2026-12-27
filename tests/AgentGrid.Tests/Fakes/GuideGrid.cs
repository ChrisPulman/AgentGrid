// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.Settings;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests.Fakes;

/// <summary>Runs the application with the two sample computers of the guide. The computers are real, only their agents are played.</summary>
internal sealed class GuideGrid : IAsyncDisposable
{
    /// <summary>The address of this computer for itself.</summary>
    private const string Loopback = "127.0.0.1";

    /// <summary>The number of agents on both computers.</summary>
    private const int Agents = 4;

    /// <summary>The folder of the computer the user works at.</summary>
    private const string StudioFolder = "studio";

    /// <summary>The limits of both computers.</summary>
    private static readonly NodeLimits _limits = new(4, 100, 0, 1, PermissionLevel.AutoEdit);

    /// <summary>Holds everything the sample writes.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The computer the user works at.</summary>
    private readonly NodeHost _studio;

    /// <summary>The computer that helps.</summary>
    private readonly NodeHost _server;

    /// <summary>Applies the theme.</summary>
    private readonly ThemeService _themes = new(Application.Current!, ThemeChoice.Light);

    /// <summary>Lets the last sub-task finish.</summary>
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Initializes a new instance of the <see cref="GuideGrid"/> class.</summary>
    /// <param name="sampler">Reads the load of the computer the user works at.</param>
    public GuideGrid(FakeSampler? sampler = null)
    {
        Store = new(Create(StudioFolder));
        _studio = Start(sampler ?? new(), "Studio PC", StudioFolder, (AgentKind.Claude, "Claude Code", "claude"), (AgentKind.Codex, "Codex", "codex"));
        _server = Start(new(), "Build server", "server", (AgentKind.Codex, "Codex", "codex"), (AgentKind.Copilot, "GitHub Copilot", "copilot"));
        var settings = Store.LoadSettings();
        var remote = _server.Endpoint;
        var server = new NodeStore(Create("server")).LoadSettings();
        var saved = new MasterSettings { Hosts = [new(server.Id, server.Name, Loopback, remote.Port, remote.Fingerprint, remote.Token)] };
        var local = new LocalNode(null, Create(StudioFolder), settings.Id, settings.Name, _studio.Endpoint with { Hosts = [Loopback] })
        {
            LoadRegistry = RegistrySample.LoadAsync,
            Startup = new FakeStartup(),
            Tailnet = new FakeTailnet(),
            Search = Neighbors,
            Access = new FakeAccess(),
        };
        Main = new(new(Create("master")), saved, _themes, local, AvaloniaScheduler.Instance);
        Window = new() { DataContext = Main };
        Window.Show();
    }

    /// <summary>Gets the files of the computer the user works at.</summary>
    public NodeStore Store { get; }

    /// <summary>Gets the computers that the application finds in the local network.</summary>
    public FakeSearch Neighbors { get; } = new();

    /// <summary>Gets the application.</summary>
    public MainViewModel Main { get; }

    /// <summary>Gets the application's window.</summary>
    public MainWindow Window { get; }

    /// <summary>Gets the folder of the sample project.</summary>
    public string Project => Path.Combine(_folder.Path, "weather-service");

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        Window.Close();
        await Main.DisposeAsync();
        await _studio.DisposeAsync();
        await _server.DisposeAsync();
        _themes.Dispose();
        _folder.Dispose();
    }

    /// <summary>Lets the last sub-task finish.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Release() => _release.SetResult();

    /// <summary>Waits until every agent is ready, and lets Claude Code lead with Codex behind it.</summary>
    /// <returns>A task that ends when they are.</returns>
    internal async Task ReadyAsync()
    {
        var nodes = Main.Settings.Nodes;
        await Wait.UntilAsync(() => IsReady(nodes));
        foreach (var node in nodes)
        {
            if (node.IsOrchestrator)
            {
                Main.ToggleOrchestrator(node);
            }
        }

        Main.ToggleOrchestrator(nodes[0]);
        Main.ToggleOrchestrator(nodes[1]);
    }

    /// <summary>Creates the sample project and opens it.</summary>
    /// <returns>A task that ends when it is open.</returns>
    internal async Task OpenProjectAsync()
    {
        _ = Directory.CreateDirectory(Project);
        _ = await RunGitAsync("init", "--quiet", "--initial-branch=main");
        await TestRepository.IdentifyAsync(Project);
        await File.WriteAllTextAsync(Path.Combine(Project, GuideDriver.ServiceFile), GuideDriver.Service[..GuideDriver.Service.IndexOf("\n\n@app.get(\"/health", StringComparison.Ordinal)]);
        await File.WriteAllTextAsync(Path.Combine(Project, "README.md"), "# Weather service\n");
        _ = await RunGitAsync("add", ".");
        _ = await RunGitAsync("commit", "--quiet", "--message", "feat: add the forecast");
        var finder = Main.Projects.Finder;
        finder.Open();
        await Wait.UntilAsync(() => finder.Entries.Length > 0);
        finder.Folder = Project;
        await finder.UseFolderAsync();
        await Wait.UntilAsync(() => Main.Projects.Selected.IsRepository);
    }

    /// <summary>Checks whether every agent of the sample is ready.</summary>
    /// <param name="nodes">The nodes that are known.</param>
    /// <returns>Whether they are.</returns>
    private static bool IsReady(IReadOnlyCollection<NodeViewModel> nodes)
    {
        var ready = 0;
        foreach (var node in nodes)
        {
            ready += node.IsReady ? 1 : 0;
        }

        return ready == Agents;
    }

    /// <summary>Runs Git in the sample project.</summary>
    /// <param name="arguments">The arguments.</param>
    /// <returns>A task that ends with Git.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task<string> RunGitAsync(params string[] arguments) => Git.ReadAsync(Project, arguments, CancellationToken.None);

    /// <summary>Creates a folder.</summary>
    /// <param name="name">Its name.</param>
    /// <returns>The folder.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private string Create(string name) => Directory.CreateDirectory(Path.Combine(_folder.Path, name)).FullName;

    /// <summary>Starts a computer of the sample.</summary>
    /// <param name="sampler">Reads its load.</param>
    /// <param name="name">Its name.</param>
    /// <param name="folder">The name of its folder.</param>
    /// <param name="agents">Its agents.</param>
    /// <returns>The computer.</returns>
    private NodeHost Start(FakeSampler sampler, string name, string folder, params (AgentKind Kind, string Name, string Program)[] agents)
    {
        var path = Create(folder);
        new NodeStore(path).SaveSettings(new()
        {
            Name = name,

            // This is another way to write the address of this machine for itself, so the sample never opens a port to the network.
            Address = "127.1",
            Port = 0,
            DefaultFolder = path,
            Limits = _limits,
            Agents = Array.ConvertAll(agents, static agent => new LocalAgent { Kind = agent.Kind, Name = agent.Name, Path = $"/home/sam/.local/bin/{agent.Program}" }),
        });
        var drivers = Array.ConvertAll<(AgentKind Kind, string Name, string Program), IAgentDriver>(agents, agent => new GuideDriver(agent.Kind, _release.Task));
        return NodeHost.TryStart(path, drivers, sampler: sampler, tailnet: new FakeTailnet { OwnName = "build.example.ts.net", OwnAddress = Loopback })!;
    }
}
