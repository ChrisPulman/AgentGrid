// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Orchestration;

namespace AgentGrid.Engine.Settings;

/// <summary>Reads and writes the node's folder.</summary>
/// <param name="folder">The folder.</param>
internal sealed class NodeStore(string folder)
{
    /// <summary>Gets the folder.</summary>
    public string Folder => folder;

    /// <summary>Gets the owner's settings file.</summary>
    public string SettingsPath { get; } = Path.Combine(folder, "node.json");

    /// <summary>Gets the certificate file.</summary>
    public string CertificatePath { get; } = Path.Combine(folder, "node.pfx");

    /// <summary>Gets the file that a running node keeps locked.</summary>
    public string LockPath { get; } = Path.Combine(folder, "node.lock");

    /// <summary>Gets the folder for files that belong to prompts.</summary>
    public string FilesPath { get; } = Path.Combine(folder, "files");

    /// <summary>Gets the folder where agents read the files of prompts.</summary>
    public string AttachedPath { get; } = Path.Combine(folder, "attached");

    /// <summary>Gets the folder for the states of projects that other hosts sent.</summary>
    public string ProjectsPath { get; } = Path.Combine(folder, "projects");

    /// <summary>Gets the folder where sub-tasks get their own copy of a project.</summary>
    public string WorkPath { get; } = Path.Combine(folder, "work");

    /// <summary>Gets the file with the token for programs of the same user on this machine.</summary>
    private string LocalTokenPath { get; } = Path.Combine(folder, "local.token");

    /// <summary>Gets the file with the limits a master chose.</summary>
    private string MasterLimitsPath { get; } = Path.Combine(folder, "master-limits.json");

    /// <summary>Gets the file with the trusted masters.</summary>
    private string MastersPath { get; } = Path.Combine(folder, "masters.json");

    /// <summary>Gets the file with the open pairing code.</summary>
    private string OfferPath { get; } = Path.Combine(folder, "pairing.json");

    /// <summary>Gets the file with the other hosts.</summary>
    private string GridPath { get; } = Path.Combine(folder, "grid.json");

    /// <summary>Gets the file with the accounts that have no usage left.</summary>
    private string AccountsPath { get; } = Path.Combine(folder, "accounts.json");

    /// <summary>Gets the file with the scheduled tasks.</summary>
    private string AgendasPath { get; } = Path.Combine(folder, "schedule.json");

    /// <summary>Gets the file with what comes after the tasks.</summary>
    private string QueuesPath { get; } = Path.Combine(folder, "queues.json");

    /// <summary>Gets the folder with the tasks this host leads.</summary>
    private string TasksPath { get; } = Path.Combine(folder, "tasks");

    /// <summary>Loads the owner's settings and creates them on first use.</summary>
    /// <returns>The settings.</returns>
    internal NodeSettings LoadSettings()
    {
        PrivateFile.CreateFolder(folder);
        if (Load(SettingsPath, EngineJsonContext.Default.NodeSettings) is { } settings)
        {
            return settings;
        }

        // The service and a command of the owner may both be the first. They must not end up with two names for the host.
        var created = new NodeSettings();
        return PrivateFile.TryCreate(SettingsPath, JsonSerializer.SerializeToUtf8Bytes(created, EngineJsonContext.Default.NodeSettings))
            ? created
            : Load(SettingsPath, EngineJsonContext.Default.NodeSettings) ?? created;
    }

    /// <summary>Saves the owner's settings. Only programs that the owner runs on the node itself call this.</summary>
    /// <param name="settings">The settings.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SaveSettings(NodeSettings settings) => Save(SettingsPath, settings, EngineJsonContext.Default.NodeSettings);

    /// <summary>Loads the limits a master chose.</summary>
    /// <returns>The limits, or <see langword="null"/> when no master has chosen any.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal NodeLimits? LoadMasterLimits() => Load(MasterLimitsPath, EngineJsonContext.Default.NodeLimits);

    /// <summary>Saves the limits a master chose, apart from the owner's settings.</summary>
    /// <param name="limits">The limits.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SaveMasterLimits(NodeLimits limits) => Save(MasterLimitsPath, limits, EngineJsonContext.Default.NodeLimits);

    /// <summary>Loads the trusted masters.</summary>
    /// <returns>The masters.</returns>
    internal TrustedMaster[] LoadMasters() => Load(MastersPath, EngineJsonContext.Default.TrustedMasterArray) ?? [];

    /// <summary>Saves the trusted masters.</summary>
    /// <param name="masters">The masters.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SaveMasters(TrustedMaster[] masters) => Save(MastersPath, masters, EngineJsonContext.Default.TrustedMasterArray);

    /// <summary>Loads the open pairing code.</summary>
    /// <returns>The offer, or <see langword="null"/> when there is none.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal PairingOffer? LoadOffer() => Load(OfferPath, EngineJsonContext.Default.PairingOffer);

    /// <summary>Saves a pairing code.</summary>
    /// <param name="offer">The offer.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SaveOffer(PairingOffer offer) => Save(OfferPath, offer, EngineJsonContext.Default.PairingOffer);

    /// <summary>Removes the pairing code.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void DeleteOffer() => File.Delete(OfferPath);

    /// <summary>Loads what each master said about the other hosts.</summary>
    /// <returns>The hosts by master.</returns>
    internal Dictionary<string, GridMember[]> LoadGrids() => LoadOrSetAside(GridPath, EngineJsonContext.Default.DictionaryStringGridMemberArray) ?? [];

    /// <summary>Saves what each master said about the other hosts.</summary>
    /// <param name="grids">The hosts by master.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SaveGrids(Dictionary<string, GridMember[]> grids) => Save(GridPath, grids, EngineJsonContext.Default.DictionaryStringGridMemberArray);

    /// <summary>Loads the scheduled tasks.</summary>
    /// <returns>What each master wants, by its credential.</returns>
    internal Dictionary<string, Agenda> LoadAgendas() => LoadOrSetAside(AgendasPath, EngineJsonContext.Default.DictionaryStringAgenda) ?? [];

    /// <summary>Saves the scheduled tasks.</summary>
    /// <param name="agendas">What each master wants, by its credential.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SaveAgendas(Dictionary<string, Agenda> agendas) => Save(AgendasPath, agendas, EngineJsonContext.Default.DictionaryStringAgenda);

    /// <summary>Loads what comes after the tasks.</summary>
    /// <returns>The queues by their task.</returns>
    internal Dictionary<Guid, QueuedTask[]> LoadQueues() => LoadOrSetAside(QueuesPath, EngineJsonContext.Default.DictionaryGuidQueuedTaskArray) ?? [];

    /// <summary>Saves what comes after the tasks.</summary>
    /// <param name="queues">The queues by their task.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SaveQueues(Dictionary<Guid, QueuedTask[]> queues) => Save(QueuesPath, queues, EngineJsonContext.Default.DictionaryGuidQueuedTaskArray);

    /// <summary>Loads the accounts that have no usage left.</summary>
    /// <returns>The limits by agent.</returns>
    internal Dictionary<string, AccountLimit> LoadAccounts() => LoadOrSetAside(AccountsPath, EngineJsonContext.Default.DictionaryStringAccountLimit) ?? [];

    /// <summary>Saves the accounts that have no usage left, so that a restart does not forget them.</summary>
    /// <param name="accounts">The limits by agent.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SaveAccounts(Dictionary<string, AccountLimit> accounts) => Save(AccountsPath, accounts, EngineJsonContext.Default.DictionaryStringAccountLimit);

    /// <summary>Loads the tasks this host was leading when it stopped, and the last ones that had ended.</summary>
    /// <returns>The tasks.</returns>
    internal List<TaskState> LoadTasks()
    {
        PrivateFile.CreateFolder(TasksPath);
        var tasks = new List<TaskState>();
        var paths = Directory.GetFiles(TasksPath, "*.json");

        // The oldest finished tasks are the first to be forgotten.
        Array.Sort(paths, static (left, right) => File.GetLastWriteTimeUtc(left).CompareTo(File.GetLastWriteTimeUtc(right)));
        foreach (var path in paths)
        {
            if (LoadOrSetAside(path, EngineJsonContext.Default.TaskState) is { } task)
            {
                tasks.Add(task);
            }
        }

        return tasks;
    }

    /// <summary>Reads the last complete checkpoint before an owner changes consent.</summary>
    /// <param name="taskId">The local task.</param>
    /// <returns>A private copy of the task state.</returns>
    /// <exception cref="IOException">The task is not yet persisted.</exception>
    internal TaskState ReadCheckpoint(Guid taskId) =>
        JsonSerializer.Deserialize(PrivateFile.Read(Path.Combine(TasksPath, $"{taskId:N}.json")), EngineJsonContext.Default.TaskState)
        ?? throw new IOException("Wait for the first task checkpoint and retry.");

    /// <summary>Saves a task.</summary>
    /// <param name="taskId">The task.</param>
    /// <param name="content">The encoded state.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SaveTask(Guid taskId, byte[] content) => PrivateFile.Write(Path.Combine(TasksPath, $"{taskId:N}.json"), content);

    /// <summary>Stores a task's local authenticated master separately from peer checkpoints.</summary>
    /// <param name="taskId">The task.</param>
    /// <param name="master">The local credential hash.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SaveTaskMaster(Guid taskId, string master) => PrivateFile.Write(Path.Combine(TasksPath, $"{taskId:N}.owner"), System.Text.Encoding.UTF8.GetBytes(master));

    /// <summary>Loads the local master authority, failing closed if no record exists.</summary>
    /// <param name="taskId">The task.</param>
    /// <returns>The local credential hash, or an empty string.</returns>
    internal string LoadTaskMaster(Guid taskId)
    {
        var path = Path.Combine(TasksPath, $"{taskId:N}.owner");
        return File.Exists(path) ? System.Text.Encoding.UTF8.GetString(PrivateFile.Read(path)) : string.Empty;
    }

    /// <summary>Remembers an authenticated standby binding without retaining prompts or memory data.</summary>
    /// <param name="state">The current leader's checkpoint.</param>
    internal void SaveStandby(TaskState state)
    {
        if (!state.Request.SharedMemory)
        {
            return;
        }

        PrivateFile.CreateFolder(TasksPath);
        var proof = StandbyProof(state, state.Leader.HostId, state.MemoryGeneration, state.Epoch);
        PrivateFile.Write(Path.Combine(TasksPath, $"{state.Request.TaskId:N}.standby"), proof);
    }

    /// <summary>Checks a transfer against the predecessor authenticated before this host restarted.</summary>
    /// <param name="state">The incoming transfer with the locally authenticated master.</param>
    /// <param name="host">The sending peer.</param>
    /// <returns>Whether the sender and the preceding generation agree.</returns>
    internal bool MatchesStandby(TaskState state, Guid host)
    {
        var path = Path.Combine(TasksPath, $"{state.Request.TaskId:N}.standby");
        return state.MemoryGeneration > 0 && state.Epoch > 0 && File.Exists(path)
            && PrivateFile.Read(path).AsSpan().SequenceEqual(StandbyProof(state, host, state.MemoryGeneration - 1, state.Epoch - 1));
    }

    /// <summary>Deletes a task.</summary>
    /// <param name="taskId">The task.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void DeleteTask(Guid taskId)
    {
        File.Delete(Path.Combine(TasksPath, $"{taskId:N}.json"));
        File.Delete(Path.Combine(TasksPath, $"{taskId:N}.owner"));
        File.Delete(Path.Combine(TasksPath, $"{taskId:N}.standby"));
    }

    /// <summary>Loads the token for programs of the same user, creating it on first use.</summary>
    /// <returns>The token.</returns>
    internal string LoadLocalToken()
    {
        if (!File.Exists(LocalTokenPath))
        {
            _ = PrivateFile.TryCreate(LocalTokenPath, System.Text.Encoding.UTF8.GetBytes(Secrets.CreateToken()));
        }

        return System.Text.Encoding.UTF8.GetString(PrivateFile.Read(LocalTokenPath));
    }

    /// <summary>Reads a file the node can do without. A damaged one is set aside, so that the node starts after a power cut.</summary>
    /// <typeparam name="T">The kind of content.</typeparam>
    /// <param name="path">The file to read.</param>
    /// <param name="type">Describes what it holds.</param>
    /// <returns>The content, or <see langword="null"/> when there is none that can be read.</returns>
    private static T? LoadOrSetAside<T>(string path, JsonTypeInfo<T> type)
        where T : class
    {
        try
        {
            return Load(path, type);
        }
        catch (InvalidDataException exception)
        {
            System.Diagnostics.Debug.WriteLine(exception.Message);
            File.Move(path, $"{path}.damaged", overwrite: true);
            return null;
        }
    }

    /// <summary>Reads a file.</summary>
    /// <typeparam name="T">The type of the content.</typeparam>
    /// <param name="path">The file.</param>
    /// <param name="type">Describes the content.</param>
    /// <returns>The content, or <see langword="null"/> when the file does not exist.</returns>
    /// <exception cref="InvalidDataException">The file is damaged.</exception>
    private static T? Load<T>(string path, JsonTypeInfo<T> type)
        where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize(PrivateFile.Read(path), type) : null;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{path} is not valid: {exception.Message}", exception);
        }
    }

    /// <summary>Writes a file.</summary>
    /// <typeparam name="T">The type of the content.</typeparam>
    /// <param name="path">The file.</param>
    /// <param name="value">The content.</param>
    /// <param name="type">Describes the content.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Save<T>(string path, T value, JsonTypeInfo<T> type)
        where T : class => PrivateFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(value, type));

    /// <summary>Encodes the minimum durable authority for one planned transfer.</summary>
    /// <param name="state">The scoped task.</param>
    /// <param name="host">The predecessor.</param>
    /// <param name="generation">The prior generation.</param>
    /// <param name="epoch">The prior epoch.</param>
    /// <returns>The private local record.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte[] StandbyProof(TaskState state, Guid host, int generation, int epoch) =>
        System.Text.Encoding.UTF8.GetBytes(FormattableString.Invariant(
            $"{state.Request.TaskId:N}|{state.MemoryId:N}|{state.Request.Project?.Id:N}|{state.Request.MasterHostId:N}|{host:N}|{generation}|{epoch}|{state.MemoryMaster}"));
}
