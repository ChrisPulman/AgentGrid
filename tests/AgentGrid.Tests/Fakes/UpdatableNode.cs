// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Core.Updates;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;
using AgentGrid.Engine.Updates;

namespace AgentGrid.Tests.Fakes;

/// <summary>Runs a real host that can update a folder with pretend programs.</summary>
internal sealed class UpdatableNode : IAsyncDisposable
{
    /// <summary>Allows some agents and never holds back.</summary>
    private static readonly NodeLimits _limits = new(4, 100, 0, 1, PermissionLevel.AutoEdit);

    /// <summary>The host's folder.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>Publishes the versions.</summary>
    private readonly TestPublisher _publisher = new();

    /// <summary>The secret of a master on another computer.</summary>
    private readonly string _token = Secrets.CreateToken();

    /// <summary>More than zero when the host has stopped.</summary>
    private int _isStopped;

    /// <summary>Initializes a new instance of the <see cref="UpdatableNode"/> class.</summary>
    /// <param name="updates">What the owner allows.</param>
    /// <param name="route">Who replaces the programs.</param>
    public UpdatableNode(UpdateChoice updates = UpdateChoice.Automatic, UpdateRoute route = UpdateRoute.InPlace)
    {
        LocalAgent[] agents = [new() { Kind = AgentKind.Claude, Name = "Agent", Path = "fake" }];
        Settings = new() { Name = "Host", Port = 0, DefaultFolder = _folder.Path, Limits = _limits, Agents = agents, Updates = updates };
        var store = new NodeStore(_folder.Path);
        store.SaveSettings(Settings);
        store.SaveMasters([new("Master", Secrets.Hash(_token), DateTimeOffset.UnixEpoch)]);
        var setup = new UpdateSetup(Programs.Program, _publisher.Trust, route, Programs.Program.NextPath, RehearseAsync, () => CanRestart);
        Host = NodeHost.TryStart(_folder.Path, [Driver], sampler: new FakeSampler(), setup: setup)!;
        Package = _publisher.Pack(TestPublisher.Newer, TestPrograms.Describe());
    }

    /// <summary>Gets the programs.</summary>
    public TestPrograms Programs { get; } = new();

    /// <summary>Gets who may publish versions for the host.</summary>
    public UpdateTrust Trust => _publisher.Trust;

    /// <summary>Gets the agent.</summary>
    public FakeDriver Driver { get; } = new();

    /// <summary>Gets the host.</summary>
    public NodeHost Host { get; }

    /// <summary>Gets the host's folder.</summary>
    public string Home => _folder.Path;

    /// <summary>Gets the host's settings.</summary>
    public NodeSettings Settings { get; }

    /// <summary>Gets the next version.</summary>
    public UpdatePackage Package { get; }

    /// <summary>Gets how a master on another computer reaches the host.</summary>
    public NodeEndpoint Remote => Host.Endpoint with { Token = _token };

    /// <summary>Gets or sets what is wrong with the next version.</summary>
    public string Problem { get; set; } = string.Empty;

    /// <summary>Gets or sets what happens while the host tries a version.</summary>
    public Func<Task> Meanwhile { get; set; } = static () => Task.CompletedTask;

    /// <summary>Gets or sets a value indicating whether nobody uses the window of the program.</summary>
    public bool CanRestart { get; set; } = true;

    /// <summary>Gets the files that masters have opened to send them.</summary>
    public List<string> Sent { get; } = [];

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        Programs.Dispose();
        _publisher.Dispose();
        _folder.Dispose();
    }

    /// <summary>Stops the host as its program does before it starts again.</summary>
    /// <returns>A task that ends when the program can start again.</returns>
    internal async Task StopAsync()
    {
        if (Interlocked.Exchange(ref _isStopped, 1) != 0)
        {
            return;
        }

        await Host.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Loads the settings from the disk.</summary>
    /// <returns>The settings.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal NodeSettings Load() => new NodeStore(_folder.Path).LoadSettings();

    /// <summary>Changes the port that the host uses after its next start.</summary>
    /// <param name="port">The port.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void UsePort(int port) => new NodeStore(_folder.Path).SaveSettings(Settings with { Port = port });

    /// <summary>Changes what the owner allows.</summary>
    /// <param name="updates">The choice.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Allow(UpdateChoice updates) => new NodeStore(_folder.Path).SaveSettings(Settings with { Updates = updates });

    /// <summary>Sends the next version as a master does.</summary>
    /// <param name="master">The master.</param>
    /// <param name="wish">What it wants.</param>
    /// <returns>What the host does.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task<UpdateStatus> SendAsync(TestMaster master, UpdateWish wish = UpdateWish.None) => SendAsync(master, Package, wish);

    /// <summary>Sends any version as a master does.</summary>
    /// <param name="master">The master.</param>
    /// <param name="package">The version.</param>
    /// <param name="wish">What it wants.</param>
    /// <returns>What the host does.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task<UpdateStatus> SendAsync(TestMaster master, UpdatePackage package, UpdateWish wish) =>
        UpdateSender.SendAsync(master.Link, new(wish, package.Content), package, OpenAsync, static (_, _) => { }, CancellationToken.None);

    /// <summary>Publishes another version.</summary>
    /// <param name="version">The version.</param>
    /// <returns>Its list.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal UpdatePackage Publish(string version) => _publisher.Pack(version, TestPrograms.Describe());

    /// <summary>Opens a file of the next version.</summary>
    /// <param name="file">The file.</param>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>The content.</returns>
    private Task<Stream> OpenAsync(UpdateFile file, CancellationToken cancellationToken)
    {
        Sent.Add(file.Name);
        return Task.FromResult<Stream>(new MemoryStream([.. "new version"u8]));
    }

    /// <summary>Tries the next version.</summary>
    /// <param name="folder">Where it is.</param>
    /// <param name="home">The host's folder.</param>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>What is wrong with it.</returns>
    private async Task<string> RehearseAsync(string folder, string home, CancellationToken cancellationToken)
    {
        var problem = File.Exists(Path.Combine(folder, ProgramFolder.NodeName)) ? Problem : $"There is no program in {folder}.";
        await Meanwhile().ConfigureAwait(false);
        return problem;
    }
}
