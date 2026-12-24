// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.Resources;
using AgentGrid.Engine.Runs;
using AgentGrid.Engine.Settings;
using ReactiveUI.Primitives;

namespace AgentGrid.Engine.Hosting;

/// <summary>Runs a node, either inside the service or inside the master application.</summary>
internal sealed class NodeHost : IAsyncDisposable
{
    /// <summary>The seconds between two reports about each run.</summary>
    private const int ReportInterval = 5;

    /// <summary>How long agents may take to stop.</summary>
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(10);

    /// <summary>How often to check whether agents have stopped.</summary>
    private static readonly TimeSpan StopInterval = TimeSpan.FromMilliseconds(50);

    /// <summary>Shows other processes that this node is running.</summary>
    private readonly FileStream _lock;

    /// <summary>Identifies the node.</summary>
    private readonly X509Certificate2 _certificate;

    /// <summary>The parts sessions share.</summary>
    private readonly NodeServices _services;

    /// <summary>Accepts masters.</summary>
    private readonly NodeServer _server;

    /// <summary>The files that travel between hosts.</summary>
    private readonly FileStore _files;

    /// <summary>The files of prompts under their own names.</summary>
    private readonly PromptFiles _promptFiles;

    /// <summary>The copies of projects.</summary>
    private readonly Workspaces _workspaces;

    /// <summary>Installs missing agents.</summary>
    private readonly AgentInstaller _installer;

    /// <summary>Reads the host's load.</summary>
    private readonly IHostSampler _sampler = HostSampler.Create();

    /// <summary>Keeps the host awake.</summary>
    private readonly IHostGuard _guard = HostGuard.Create();

    /// <summary>Stops the node.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Passes changed limits to the scheduler.</summary>
    private readonly IDisposable _limitChanges;

    /// <summary>The node's background work.</summary>
    private Task _work = Task.CompletedTask;

    /// <summary>Initializes a new instance of the <see cref="NodeHost"/> class.</summary>
    /// <param name="store">The node's folder.</param>
    /// <param name="drivers">The supported agents.</param>
    /// <param name="install">Installs a missing agent.</param>
    /// <param name="processLock">The file that shows the node is running.</param>
    private NodeHost(NodeStore store, IAgentDriver[] drivers, Func<AgentPackage, CancellationToken, Task> install, FileStream processLock)
    {
        _lock = processLock;
        var owner = new OwnerSettings(store);
        var settings = owner.Current;
        _certificate = NodeCertificate.Load(store);
        var version = typeof(NodeHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;
        var identity = new NodeIdentity(settings.Id, settings.Name, RuntimeInformation.RuntimeIdentifier, version, HostAddresses.Find(settings.Address, settings.IsPrivate));
        var limits = new NodeLimitsPolicy(store, settings.Limits);
        var catalog = new AgentCatalog(owner, drivers, TimeProvider.System);
        _files = new(store.FilesPath, TimeProvider.System);
        _promptFiles = new(store.AttachedPath, _files, TimeProvider.System);
        _workspaces = new(store.ProjectsPath, store.WorkPath, _files);
        var launcher = new RunLauncher(catalog, _workspaces, _promptFiles);
        var scheduler = new RunScheduler(launcher.LaunchAsync, launcher.Release, limits.Current.Value, TimeProvider.System, Environment.ProcessorCount);
        Endpoint = new([HostAddresses.FindOwn(settings.Address)], settings.Port, CertificatePin.GetFingerprint(_certificate), store.LoadLocalToken());
        var grid = new GridDirectory(store);
        var orchestrator = new OrchestratorService(identity, () => Endpoint, owner, store, grid, _files, TimeProvider.System);
        _installer = new(owner, drivers, install);
        var calls = new CallService(limits, _files, _workspaces, new(() => owner.Current.DefaultFolder), _installer);
        _services = new(owner, identity, limits, catalog, scheduler, grid, orchestrator, calls);
        _limitChanges = limits.Current.Subscribe(scheduler.SetLimits);
        _server = new(_services, new(store, grid, TimeProvider.System), _certificate);
    }

    /// <summary>Gets the address and token for programs of the same user on this machine.</summary>
    public NodeEndpoint Endpoint { get; private set; }

    /// <summary>Gets a value indicating whether no agent works or waits.</summary>
    public bool IsIdle => _services.Scheduler.IsIdle;

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (_stop.IsCancellationRequested)
        {
            return;
        }

        // Tasks are only suspended, so that they continue when the host starts again.
        await _services.Orchestrator.SuspendAsync().ConfigureAwait(false);
        _services.Scheduler.CancelAll();
        await WaitForAgentsAsync().ConfigureAwait(false);
        await _stop.CancelAsync().ConfigureAwait(false);
        await _work.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await _services.Orchestrator.DisposeAsync().ConfigureAwait(false);
        _limitChanges.Dispose();
        _server.Dispose();
        await _services.Calls.DisposeAsync().ConfigureAwait(false);
        _installer.Dispose();
        _services.Scheduler.Dispose();
        await _workspaces.DisposeAsync().ConfigureAwait(false);
        _services.Catalog.Dispose();
        _services.Limits.Dispose();
        (_sampler as IDisposable)?.Dispose();
        _guard.Dispose();
        _certificate.Dispose();
        _stop.Dispose();
        await _lock.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Starts a node unless one already uses the folder.</summary>
    /// <param name="folder">The node's folder.</param>
    /// <param name="drivers">The supported agents, or <see langword="null"/> for all of them.</param>
    /// <param name="install">Installs a missing agent, or <see langword="null"/> for the installers of the makers.</param>
    /// <returns>The node, or <see langword="null"/> when another process runs it.</returns>
    internal static NodeHost? TryStart(string folder, IAgentDriver[]? drivers = null, Func<AgentPackage, CancellationToken, Task>? install = null)
    {
        PrivateFile.CreateFolder(folder);
        var store = new NodeStore(folder);
        FileStream processLock;
        try
        {
            processLock = new(store.LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }

        try
        {
            var host = new NodeHost(store, drivers ?? AgentProducts.CreateDrivers(), install ?? PackageInstaller.InstallAsync, processLock);
            host.Start();
            return host;
        }
        catch
        {
            processLock.Dispose();
            throw;
        }
    }

    /// <summary>Reads how to reach the node on this machine, whether or not it is running.</summary>
    /// <param name="folder">The node's folder.</param>
    /// <returns>The address and token.</returns>
    internal static NodeEndpoint ReadEndpoint(string folder)
    {
        var store = new NodeStore(folder);
        var settings = store.LoadSettings();
        using var certificate = NodeCertificate.Load(store);
        return new([HostAddresses.FindOwn(settings.Address)], settings.Port, CertificatePin.GetFingerprint(certificate), store.LoadLocalToken());
    }

    /// <summary>Creates a code that lets a master use the node on this machine, whether or not it is running.</summary>
    /// <param name="folder">The node's folder.</param>
    /// <param name="address">The address the master will use, or an empty string for this machine's name.</param>
    /// <returns>The code.</returns>
    internal static PairingTicket CreateTicket(string folder, string address)
    {
        var store = new NodeStore(folder);
        var settings = store.LoadSettings();
        var tailscale = settings.IsPrivate ? HostAddresses.FindPrivate() : string.Empty;
        var openAddress = tailscale.Length > 0 ? tailscale : Environment.MachineName;
        var ownAddress = settings.Address == NodeSettings.LoopbackAddress ? NodeSettings.LoopbackAddress : openAddress;
        var code = NodeAuthority.CreateOffer(store, TimeProvider.System);
        return new(address.Length > 0 ? address : ownAddress, settings.Port, code, ReadEndpoint(folder).Fingerprint);
    }

    /// <summary>Waits until the node is told to stop.</summary>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>A task that fails when the node can no longer serve.</returns>
    internal async Task RunUntilAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _work.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            System.Diagnostics.Debug.WriteLine("The node is stopping.");
        }
    }

    /// <summary>Opens the port and starts the background work.</summary>
    private void Start()
    {
        _server.Start();
        Endpoint = Endpoint with { Port = _server.Port };
        _work = Task.WhenAll(
            Task.Run(() => _server.RunAsync(_stop.Token)),
            Task.Run(MeasureAsync),
            Task.Run(CleanUpAsync),
            Task.Run(() => _services.Catalog.RefreshAsync(_stop.Token)),
            Task.Run(() => _services.Orchestrator.RunAsync(_stop.Token)));
    }

    /// <summary>Deletes what is no longer needed, now and then once a day.</summary>
    /// <returns>A task that ends with the node.</returns>
    private async Task CleanUpAsync()
    {
        await _workspaces.CleanUpAsync(TimeProvider.System.GetUtcNow().UtcDateTime, _stop.Token).ConfigureAwait(false);
        using var timer = new PeriodicTimer(TimeSpan.FromDays(1));
        do
        {
            _files.CleanUp();
            _promptFiles.CleanUp();
        }
        while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false));
    }

    /// <summary>Reads the host's load once a second.</summary>
    /// <returns>A task that ends with the node.</returns>
    private async Task MeasureAsync()
    {
        var meter = new LoadMeter();
        _ = meter.Add(_sampler.Read());
        var seconds = 0;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
        {
            _services.Scheduler.SetLoad(meter.Add(_sampler.Read()));
            _guard.Hold(HostGuard.Choose(_services.Settings.Current.Awake, !IsIdle || _services.Orchestrator.HasWork));
            _services.Catalog.ReleaseLimits();
            if (_services.Settings.Reload())
            {
                _services.Limits.SetOwner(_services.Settings.Current.Limits);
                _server.Listen(_services.Settings.Current.Address);
                _ = _services.Catalog.RefreshAsync(_stop.Token);
            }
            else if (!_server.IsListening)
            {
                _server.Listen(_services.Settings.Current.Address);
            }

            seconds++;
            if (seconds % ReportInterval != 0)
            {
                continue;
            }

            _services.Scheduler.ReportProgress();
            _server.DropRevoked();
        }
    }

    /// <summary>Waits until the agents have stopped.</summary>
    /// <returns>A task that ends when no agent runs or time is up.</returns>
    private async Task WaitForAgentsAsync()
    {
        using var deadline = new CancellationTokenSource(StopTimeout);
        using var timer = new PeriodicTimer(StopInterval);
        while (!_services.Scheduler.IsIdle && !deadline.IsCancellationRequested)
        {
            _ = await timer.WaitForNextTickAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }
}
