// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Core.Updates;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.Resources;
using AgentGrid.Engine.Runs;
using AgentGrid.Engine.Settings;
using AgentGrid.Engine.Updates;
using ReactiveUI.Primitives;

namespace AgentGrid.Engine.Hosting;

/// <summary>Runs a node, either inside the service or inside the master application.</summary>
internal sealed class NodeHost : IAsyncDisposable
{
    /// <summary>The seconds between two reports about each run.</summary>
    private const int ReportInterval = 5;

    /// <summary>The seconds a changed network gets before its addresses are read.</summary>
    private const int SettleSeconds = 3;

    /// <summary>How often to look for a node that has to answer.</summary>
    private const int MaxChecks = 4;

    /// <summary>After how many short checks the agents are asked for everything again.</summary>
    private const int AgentRefreshInterval = 24;

    /// <summary>How often to ask whether the accounts of the agents have usage left.</summary>
    private static readonly TimeSpan AgentCheckInterval = TimeSpan.FromMinutes(10);

    /// <summary>The time between these attempts.</summary>
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);

    /// <summary>How long the host waits for its agents, and then keeps new ones away, in turns.</summary>
    private static readonly TimeSpan ClosingTime = TimeSpan.FromMinutes(30);

    /// <summary>How long a task of this host may put off an update that separates it from the other hosts.</summary>
    private static readonly TimeSpan TaskTime = TimeSpan.FromHours(12);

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
    private readonly IHostSampler _sampler;

    /// <summary>The node's folder.</summary>
    private readonly string _folder;

    /// <summary>Sets up the private network.</summary>
    private readonly TailnetService _tailnet;

    /// <summary>Keeps the host awake.</summary>
    private readonly IHostGuard _guard = HostGuard.Create();

    /// <summary>Stops the node.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Passes changed limits to the scheduler.</summary>
    private readonly IDisposable _limitChanges;

    /// <summary>The questions the user has been told about.</summary>
    private readonly HashSet<int> _questions = [];

    /// <summary>The port, the certificate and the token for programs of the same user.</summary>
    private NodeEndpoint _endpoint;

    /// <summary>The seconds until the addresses are read again after a change of the network, or zero.</summary>
    private int _settling;

    /// <summary>The node's background work.</summary>
    private Task _work = Task.CompletedTask;

    /// <summary>Initializes a new instance of the <see cref="NodeHost"/> class.</summary>
    /// <param name="store">The node's folder.</param>
    /// <param name="drivers">The supported agents.</param>
    /// <param name="packaging">Gets the programs of agents.</param>
    /// <param name="sampler">Reads the host's load.</param>
    /// <param name="processLock">The file that shows the node is running.</param>
    /// <param name="setup">How the program can be updated, or <see langword="null"/>.</param>
    /// <param name="tailnet">The private network.</param>
    private NodeHost(
        NodeStore store,
        IAgentDriver[] drivers,
        AgentPackaging packaging,
        IHostSampler sampler,
        FileStream processLock,
        UpdateSetup? setup,
        ITailnet tailnet)
    {
        (_lock, _sampler, _folder) = (processLock, sampler, store.Folder);
        var owner = new OwnerSettings(store);
        var settings = owner.Current;
        _certificate = NodeCertificate.Load(store);
        var addresses = HostAddresses.Find(settings.Address, settings.IsPrivate);
        var identity = new NodeIdentity(settings.Id, settings.Name, RuntimeInformation.RuntimeIdentifier, ProgramVersion.Current, addresses) { Cloud = settings.Cloud };
        var limits = new NodeLimitsPolicy(store, settings.Limits);
        var catalog = new AgentCatalog(store, owner, drivers, TimeProvider.System, packaging.FindUpdate);
        _files = new(store.FilesPath, TimeProvider.System);
        _promptFiles = new(store.AttachedPath, _files, TimeProvider.System);
        _workspaces = new(store.ProjectsPath, store.WorkPath, _files);
        var launcher = new RunLauncher(catalog, _workspaces, _promptFiles, new(Path.Combine(store.Folder, "bundles")), new(store.Folder));
        var scheduler = new RunScheduler(launcher.LaunchAsync, launcher.Release, limits.Current.Value, TimeProvider.System, Environment.ProcessorCount, identity.Id);
        _endpoint = new([], settings.Port, CertificatePin.GetFingerprint(_certificate), store.LoadLocalToken());
        var grid = new GridDirectory(store) { Search = packaging.FindUpdate is null ? null : LocalNetwork.Shared };
        var authority = new NodeAuthority(store, grid, TimeProvider.System);
        var orchestrator = new OrchestratorService(identity, () => Endpoint with { Token = authority.ProviderToken }, owner, store, grid, _files, TimeProvider.System);
        _installer = new(owner, drivers, packaging.Install);
        var updates = new UpdateService(store.Folder, setup, _files, owner, TryHold, TimeProvider.System);
        var updater = new AgentUpdater(_installer, owner, drivers, packaging, TryHoldAgents);
        _tailnet = new(tailnet, owner);
        var projects = new ProjectService(() => owner.Current.DefaultFolder, identity.Id, () => orchestrator.HasWork || !scheduler.IsIdle);
        var runtime = new BotRuntime(
            identity.Id,
            authority.IsMaster,
            id => catalog.IsReady(id) == true && catalog.TryFind(id, out var agent, out _) && agent.Cloud.Length == 0,
            () => limits.Current.Value.MaxPermission,
            (request, master) => orchestrator.Start(request, null, master),
            orchestrator.Find,
            TimeProvider.System);
        var calls = new CallService(limits, _files, _workspaces, projects, new(updater, _tailnet), updates, (catalog.FindAsync, orchestrator.MemoryAsync))
        {
            Scheduler = scheduler,
            Bots = new(store.Folder, runtime),
            CanControlTask = orchestrator.AllowsTask,
            Conversations = orchestrator,
            ExternalTasks = (master, request) => orchestrator.StartExternal(
                ExternalTaskPolicy.Require(
                    request,
                    identity.Id,
                    id => catalog.IsReady(id) == true && catalog.TryFind(id, out var agent, out _) && agent.Cloud.Length == 0),
                master),
            Terminals = new(store.Folder, scheduler.Leases, new(identity.Id, orchestrator, catalog)),
            Notebooks = new(store.Folder, () => limits.Current.Value, () => scheduler.Status.Value, TimeProvider.System),
        };
        var schedule = new ScheduleService(store, identity.Id, StartScheduled, catalog.IsReady, authority.IsMaster, TimeProvider.System);
        _services = new(owner, identity, limits, catalog, scheduler, grid, orchestrator, schedule, calls, updates, new(identity.Addresses));
        _limitChanges = limits.Current.Subscribe(scheduler.SetLimits);
        _server = new(_services, authority, _certificate);
    }

    /// <summary>Gets the address and token for programs of the same user on this machine.</summary>
    public NodeEndpoint Endpoint => _endpoint with { Hosts = HostAddresses.FindOwn(_services.Settings.Current.Address) };

    /// <summary>Gets a task that ends when the program has to stop the node and start again, because another version takes over.</summary>
    public Task Replaced => _services.Updates.Ready;

    /// <summary>Gets a value indicating whether the node listens on the address that its owner has chosen. This computer may not have it at the moment.</summary>
    public bool IsAtChosenAddress => _server.IsAtChosenAddress;

    /// <summary>Gets a value indicating whether no agent works or waits.</summary>
    public bool IsIdle => _services.Scheduler.IsIdle;

    /// <summary>Gets or sets what shows a question to the user of this computer. It is only used while no master follows the task.</summary>
    public Action? CallUser { get; set; }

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
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        await _stop.CancelAsync().ConfigureAwait(false);
        await _work.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _services.Schedule.Dispose();
        await _services.Orchestrator.DisposeAsync().ConfigureAwait(false);
        _limitChanges.Dispose();
        _server.Dispose();
        await _services.Calls.DisposeAsync().ConfigureAwait(false);
        _installer.Dispose();
        _tailnet.Dispose();
        _services.Scheduler.Dispose();
        await _workspaces.DisposeAsync().ConfigureAwait(false);
        _services.Catalog.Dispose();
        _services.Limits.Dispose();
        _services.Addresses.Dispose();
        (_sampler as IDisposable)?.Dispose();
        _guard.Dispose();
        _certificate.Dispose();
        _stop.Dispose();

        // The lock comes last, so that no other program starts the node while its files change.
        await _services.Updates.FinishAsync().ConfigureAwait(false);
        _services.Updates.Dispose();
        await _lock.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Starts a node unless one already uses the folder.</summary>
    /// <param name="folder">The node's folder.</param>
    /// <param name="drivers">The supported agents, or <see langword="null"/> for all of them.</param>
    /// <param name="packaging">Gets the programs of agents, or <see langword="null"/> for the installers of the makers.</param>
    /// <param name="sampler">Reads the load, or <see langword="null"/> to ask the operating system.</param>
    /// <param name="setup">How the program can be updated, or <see langword="null"/> when it cannot.</param>
    /// <param name="tailnet">The private network, or <see langword="null"/> for Tailscale.</param>
    /// <returns>The node, or <see langword="null"/> when another process runs it.</returns>
    internal static NodeHost? TryStart(
        string folder,
        IAgentDriver[]? drivers = null,
        AgentPackaging? packaging = null,
        IHostSampler? sampler = null,
        UpdateSetup? setup = null,
        ITailnet? tailnet = null)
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
            var host = new NodeHost(
                store,
                drivers ?? AgentProducts.CreateDrivers(),
                packaging ?? new(PackageInstaller.InstallAsync, drivers is null ? AgentUpdates.FindAsync : null),
                sampler ?? HostSampler.Create(),
                processLock,
                setup,
                tailnet ?? new Tailscale());
            host.Start();
            return host;
        }
        catch
        {
            processLock.Dispose();
            throw;
        }
    }

    /// <summary>Checks whether another program runs the node.</summary>
    /// <param name="folder">The node's folder.</param>
    /// <returns>Whether one does.</returns>
    internal static bool IsRunning(string folder)
    {
        var path = new NodeStore(folder).LockPath;
        try
        {
            if (File.Exists(path))
            {
                using var probe = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }

            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return true;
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
        return new(HostAddresses.FindOwn(settings.Address), settings.Port, CertificatePin.GetFingerprint(certificate), store.LoadLocalToken());
    }

    /// <summary>Creates a code that lets a master use the node on this machine, whether or not it is running.</summary>
    /// <param name="folder">The node's folder.</param>
    /// <param name="address">The address the master will use, or an empty string for all of this machine's.</param>
    /// <returns>The code.</returns>
    internal static PairingTicket CreateTicket(string folder, string address)
    {
        var store = new NodeStore(folder);
        var settings = store.LoadSettings();
        var hosts = address.Length > 0 ? new[] { address } : HostAddresses.FindForPairing(HostAddresses.Locate(settings.Address), settings.IsPrivate);
        var ticket = PairingTicket.Create(hosts, settings.Port, ReadEndpoint(folder).Fingerprint);
        NodeAuthority.Offer(store, TimeProvider.System, ticket);
        return ticket;
    }

    /// <summary>Checks whether a node answers on this machine at the port that a pairing code names. It does not use the code up.</summary>
    /// <param name="folder">The node's folder.</param>
    /// <returns>What to do first, or an empty string when the code can be used.</returns>
    internal static async Task<string> CheckAsync(string folder)
    {
        var endpoint = ReadEndpoint(folder);
        if (!HostAddresses.IsHere(IPAddress.Parse(endpoint.Hosts[0])))
        {
            return $"This computer does not have the address {endpoint.Hosts[0]} at the moment, so no other computer can use the code. Choose another address for AgentGrid, or wait until it is back.";
        }

        return await AnswersAsync(endpoint).ConfigureAwait(false)
            ? string.Empty
            : $"No AgentGrid node answers on port {endpoint.Port} of this computer, so the code does not work yet. Start AgentGrid here, or start it again when you have changed the port.";
    }

    /// <summary>Checks whether a node answers.</summary>
    /// <param name="endpoint">How to reach it.</param>
    /// <returns>Whether it does.</returns>
    internal static async Task<bool> AnswersAsync(NodeEndpoint endpoint)
    {
        using var timer = new PeriodicTimer(CheckInterval);
        for (var attempt = 1; attempt < MaxChecks; attempt++)
        {
            try
            {
                await using var channel = await HostFinder.FindAsync(endpoint, CancellationToken.None).ConfigureAwait(false);
                return true;
            }
            catch (IOException exception)
            {
                // A node that has just got another address needs a moment.
                System.Diagnostics.Debug.WriteLine(exception.Message);
                _ = await timer.WaitForNextTickAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }

        return false;
    }

    /// <summary>Waits until the node is told to stop, or has to make room for another version.</summary>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>A task that fails when the node can no longer serve.</returns>
    internal async Task RunUntilAsync(CancellationToken cancellationToken)
    {
        try
        {
            await (await Task.WhenAny(_work, Replaced).WaitAsync(cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            System.Diagnostics.Debug.WriteLine("The node is stopping.");
        }
    }

    /// <summary>Rechecks checkout ownership when a stored agenda fires.</summary>
    /// <param name="request">The due task.</param>
    /// <param name="master">Authenticated agenda owner.</param>
    private void StartScheduled(TaskRequest request, string master)
    {
        _services.RequireTaskPaths(new(PeerRole.Master, master, false), request);
        _services.Orchestrator.Start(request, null, master);
    }

    /// <summary>Opens the port and starts the background work.</summary>
    private void Start()
    {
        _server.Start();
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        _endpoint = _endpoint with { Port = _server.Port };

        // Register saved tasks before the server can publish its first run list or handle AttachRun.
        var orchestration = _services.Orchestrator.RunAsync(_stop.Token);
        _work = Task.WhenAll(
            orchestration,
            Task.Run(() => _server.RunAsync(_stop.Token)),
            Task.Run(MeasureAsync),
            Task.Run(CleanUpAsync),
            Task.Run(() => _services.Updates.RunAsync(_stop.Token)),
            Task.Run(WatchAgentsAsync),
            Task.Run(() => _services.Calls.Bots!.RunAsync(_stop.Token)),
            Task.Run(() => _services.Schedule.RunAsync(_stop.Token)));
    }

    /// <summary>Stops starting agents for an update, unless the host has something to do that must not be cut off.</summary>
    /// <param name="request">What the update needs, or <see langword="null"/> when it needs nothing at the moment.</param>
    /// <returns>Whether the program can stop now.</returns>
    private bool TryHold(UpdateHold? request)
    {
        if (request is not { } hold)
        {
            _services.Scheduler.SetClosing(false);
            return false;
        }

        // A busy host never finds a gap between its agents by itself. So it keeps new ones away now and then, but never for good.
        _services.Scheduler.SetClosing(uint.IsOddInteger((uint)(hold.Waited / ClosingTime)));
        var canStop = _services.Calls.IsIdle && (!hold.HasOtherProtocol || hold.Waited > TaskTime || !_services.Orchestrator.HasWork);
        return (hold.IsNow || canStop) && _services.Scheduler.TryHold(hold.IsNow);
    }

    /// <summary>Keeps agents from work while they get a newer version, or lets them work again.</summary>
    /// <param name="ids">The agents.</param>
    /// <param name="isNeeded">Whether to keep them from work.</param>
    /// <returns>Whether none of them is at work.</returns>
    private bool TryHoldAgents(string[] ids, bool isNeeded)
    {
        if (isNeeded && _services.Scheduler.IsAtWork(ids))
        {
            return false;
        }

        // An agent that gets work at this moment is noticed by the second look.
        _services.Catalog.SetUpdating(ids, isNeeded);
        if (isNeeded && !_services.Scheduler.IsAtWork(ids))
        {
            return true;
        }

        // What the agent offers can be new, and it was not asked in the meantime.
        _services.Catalog.SetUpdating(ids, isUpdating: false);
        _ = _services.Catalog.RefreshAsync(_stop.Token);
        return false;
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

    /// <summary>Looks for agents, and then keeps what is known about them right.</summary>
    /// <returns>A task that ends with the node.</returns>
    private async Task WatchAgentsAsync()
    {
        await _services.Catalog.RefreshAsync(_stop.Token).ConfigureAwait(false);
        using var timer = new PeriodicTimer(AgentCheckInterval);
        for (var count = 1; await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false); count++)
        {
            // An agent can get new models without a new version.
            await (count % AgentRefreshInterval == 0 ? _services.Catalog.RefreshAsync(_stop.Token) : _services.Catalog.CheckAsync(_stop.Token)).ConfigureAwait(false);
        }
    }

    /// <summary>Lists the folders that agents write to. Most use the folder for temporary files as well.</summary>
    /// <returns>The folders.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private HashSet<string> ListFolders() => [_folder, Path.GetTempPath(), _services.Settings.Current.DefaultFolder, .. _services.Scheduler.ListFolders()];

    /// <summary>Reads the host's load once a second.</summary>
    /// <returns>A task that ends with the node.</returns>
    private async Task MeasureAsync()
    {
        var meter = new LoadMeter();
        var disks = new DiskMeter(_sampler);
        _ = meter.Add(_sampler.Read());
        var seconds = 0;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
        {
            _services.Scheduler.SetLoad(meter.Add(_sampler.Read()) with { Disk = disks.Read(ListFolders()) });
            _guard.Hold(HostGuard.Choose(_services.Settings.Current.Awake, !IsIdle || _services.Orchestrator.HasWork));
            _services.Catalog.ReleaseLimits();
            if (_services.Settings.Reload())
            {
                _services.Limits.SetOwner(_services.Settings.Current.Limits);
                await MoveAsync().ConfigureAwait(false);
                _ = _services.Catalog.RefreshAsync(_stop.Token);
            }
            else if (!_server.IsListening || (!_server.IsAtChosenAddress && seconds % ReportInterval == 0))
            {
                // Another program had the port, or the network was not there.
                await MoveAsync().ConfigureAwait(false);
            }

            await SettleAsync().ConfigureAwait(false);
            seconds++;
            if (seconds % ReportInterval != 0)
            {
                continue;
            }

            _services.Scheduler.ReportProgress();
            _server.DropRevoked();
            ShowQuestions();
        }
    }

    /// <summary>Reads the addresses again a moment after a change of the network.</summary>
    /// <returns>A task that ends when the peers know them.</returns>
    private async Task SettleAsync()
    {
        if (Volatile.Read(ref _settling) <= 0 || Interlocked.Decrement(ref _settling) != 0)
        {
            return;
        }

        _server.LeaveMissingAddress();
        await MoveAsync().ConfigureAwait(false);
    }

    /// <summary>Calls the user when a task has a new question and no master shows it.</summary>
    private void ShowQuestions()
    {
        if (_services.Orchestrator.FindQuestions(_questions))
        {
            CallUser?.Invoke();
        }
    }

    /// <summary>Listens on the address that the owner has chosen and tells the peers about it.</summary>
    /// <returns>A task that ends when that is done, or not possible now.</returns>
    private async Task MoveAsync()
    {
        await _server.ListenAsync(HostAddresses.Locate(_services.Settings.Current.Address), _stop.Token).ConfigureAwait(false);
        _server.UpdateAddresses();
    }

    /// <summary>Reads the addresses again soon. One change of a network raises this several times.</summary>
    /// <param name="sender">The network.</param>
    /// <param name="e">The change.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnNetworkChanged(object? sender, EventArgs e) => Interlocked.Exchange(ref _settling, SettleSeconds);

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
