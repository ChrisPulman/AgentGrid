// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Settings;
using ReactiveUI.Primitives;

namespace AgentGrid.Tests.Fakes;

/// <summary>Holds a list of agents whose programs are empty files, and what the list has published.</summary>
internal sealed class TestCatalog : IDisposable
{
    /// <summary>The folder with the settings and the programs.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>Finds newer versions.</summary>
    private readonly Func<AgentSpec, string, CancellationToken, Task<AgentUpdate>>? _findUpdate;

    /// <summary>How long an agent may take.</summary>
    private readonly TimeSpan? _patience;

    /// <summary>The owner's settings.</summary>
    private OwnerSettings _owner;

    /// <summary>Records what is published.</summary>
    private IDisposable _subscription;

    /// <summary>The number of lists that were published.</summary>
    private volatile int _count;

    /// <summary>The last list.</summary>
    private volatile AgentInstallation[] _current = [];

    /// <summary>Initializes a new instance of the <see cref="TestCatalog"/> class.</summary>
    /// <param name="driver">Plays the agents.</param>
    /// <param name="names">The names of the agents.</param>
    /// <param name="findUpdate">Finds newer versions, or <see langword="null"/>.</param>
    /// <param name="patience">How long an agent may take, or <see langword="null"/> for the usual time.</param>
    public TestCatalog(
        CatalogDriver driver,
        string[] names,
        Func<AgentSpec, string, CancellationToken, Task<AgentUpdate>>? findUpdate = null,
        TimeSpan? patience = null)
    {
        (Driver, _findUpdate, _patience) = (driver, findUpdate, patience);
        Store = new(_folder.Path);
        Save(names);
        _owner = new(Store);
        List = Open(out _subscription);
    }

    /// <summary>Gets the player of the agents.</summary>
    public CatalogDriver Driver { get; }

    /// <summary>Gets the node's files.</summary>
    public NodeStore Store { get; }

    /// <summary>Gets the clock.</summary>
    public ManualTime Time { get; } = new();

    /// <summary>Gets the list to test.</summary>
    public AgentCatalog List { get; private set; }

    /// <summary>Gets the agents that were published last.</summary>
    public AgentInstallation[] Current => _current;

    /// <summary>Gets how many lists were published.</summary>
    public int Count => _count;

    /// <inheritdoc/>
    public void Dispose()
    {
        _subscription.Dispose();
        List.Dispose();
        _folder.Dispose();
    }

    /// <summary>Finds an agent in the last list.</summary>
    /// <param name="name">Its name.</param>
    /// <returns>The agent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal AgentInstallation Find(string name) => Array.Find(_current, agent => agent.Name == name)!;

    /// <summary>Changes which agents there are.</summary>
    /// <param name="names">Their names.</param>
    internal void SetAgents(params string[] names)
    {
        var changedAt = File.GetLastWriteTimeUtc(Store.SettingsPath);
        Save(names);

        // Two changes can come within one tick of the clock of the file system.
        File.SetLastWriteTimeUtc(Store.SettingsPath, changedAt.AddMinutes(1));
        _ = _owner.Reload();
    }

    /// <summary>Changes the program of an agent, as an update does.</summary>
    /// <param name="name">The name of the agent.</param>
    internal void Replace(string name)
    {
        var path = GetPath(name);
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(1));
    }

    /// <summary>Starts again with what is on the disk, as a host does.</summary>
    internal void Restart()
    {
        _subscription.Dispose();
        List.Dispose();
        _owner = new(Store);
        List = Open(out _subscription);
    }

    /// <summary>Opens the list.</summary>
    /// <param name="subscription">Records what it publishes.</param>
    /// <returns>The list.</returns>
    private AgentCatalog Open(out IDisposable subscription)
    {
        var list = new AgentCatalog(Store, _owner, [Driver], Time, _findUpdate, _patience);
        subscription = list.Installations.Subscribe(value =>
        {
            _current = value;
            _ = Interlocked.Increment(ref _count);
        });
        return list;
    }

    /// <summary>Saves which agents there are.</summary>
    /// <param name="names">Their names.</param>
    private void Save(string[] names)
    {
        foreach (var name in names)
        {
            if (!File.Exists(GetPath(name)))
            {
                File.WriteAllBytes(GetPath(name), []);
            }
        }

        var agents = Array.ConvertAll(names, name => new LocalAgent { Kind = Driver.Kind, Name = name, Path = GetPath(name) });
        Store.SaveSettings(new() { DefaultFolder = _folder.Path, Agents = agents });
    }

    /// <summary>Gets the program of an agent.</summary>
    /// <param name="name">The name of the agent.</param>
    /// <returns>The file.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private string GetPath(string name) => Path.Combine(_folder.Path, $"{name}.agent");
}
