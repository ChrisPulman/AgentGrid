// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows one node: an agent on a host, and how the grid uses it.</summary>
internal sealed class NodeViewModel : ViewModel
{
    /// <summary>What to do when the user does not wait for the reset.</summary>
    private const string Early = "If you top it up earlier, choose Use again.";

    /// <summary>The entry that leaves the choice to the agent.</summary>
    private const string OwnChoice = "Agent's default";

    /// <summary>Tells the master to save.</summary>
    private readonly Action _onChanged;

    /// <summary>The agent.</summary>
    private AgentInstallation _agent;

    /// <summary>Whether the host is connected.</summary>
    private bool _isOnline = true;

    /// <summary>Whether values are being loaded.</summary>
    private bool _isLoading = true;

    /// <summary>Initializes a new instance of the <see cref="NodeViewModel"/> class.</summary>
    /// <param name="hostId">The host.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="setup">How the grid uses the node.</param>
    /// <param name="onChanged">Tells the master to save.</param>
    public NodeViewModel(Guid hostId, AgentInstallation agent, NodeSetup? setup, Action onChanged)
    {
        HostId = hostId;
        _onChanged = onChanged;
        _agent = agent;
        setup ??= new(hostId, agent.Id, string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty, IsWorker: true, 0);
        Permission = setup.Permission;
        WorkingDirectory = setup.WorkingDirectory;
        Instructions = setup.Instructions;
        IsWorker = setup.IsWorker;
        Rank = setup.Rank;
        Model = setup.Model.Length > 0 ? setup.Model : OwnChoice;
        Effort = setup.Effort.Length > 0 ? setup.Effort : OwnChoice;
        _isLoading = false;
        Update(agent);
    }

    /// <summary>Gets the access levels.</summary>
    public static PermissionLevel[] Permissions { get; } = [PermissionLevel.ReadOnly, PermissionLevel.Supervised, PermissionLevel.AutoEdit, PermissionLevel.Full];

    /// <summary>Gets the host.</summary>
    public Guid HostId { get; }

    /// <summary>Gets what the host publishes about the agent.</summary>
    public AgentInstallation Agent => _agent;

    /// <summary>Gets the skills and MCP servers.</summary>
    public ToolListViewModel Tools { get; } = new();

    /// <summary>Gets the folders of the host.</summary>
    public NodeFolderViewModel? Folders { get; init; }

    /// <summary>Gets the connection to its host.</summary>
    public NodeLink? Link { get; init; }

    /// <summary>Gets the agent's identifier on the host.</summary>
    public string InstallationId => _agent.Id;

    /// <summary>Gets the agent's name.</summary>
    public string Name => _agent.Name;

    /// <summary>Gets the name of the node and its host.</summary>
    public string FullName => $"{_agent.Name} on {HostName}";

    /// <summary>Gets or sets the name of its host.</summary>
    public string HostName
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(FullName));
            }
        }
    } = string.Empty;

    /// <summary>Gets the name and version of the agent.</summary>
    public string Heading => $"{_agent.Name} {_agent.Version}";

    /// <summary>Gets the models to choose from.</summary>
    public string[] Models { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets the efforts to choose from.</summary>
    public string[] Efforts { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets what the node uses or why it cannot be used.</summary>
    public string Summary { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the color of the state.</summary>
    public Tone Tone { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether its account has no usage left, so that it gets no work.</summary>
    public bool IsUsedUp { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the account gets new usage by itself, so that nobody has to pay.</summary>
    public bool IsRefilling { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the user can say that the account has usage again. An older host does not listen to that.</summary>
    public bool CanUseAgain => IsUsedUp && _agent.Account != AccountState.Unknown;

    /// <summary>Gets the name and the state, for a screen reader.</summary>
    public string Label => $"{Name}, {Summary}";

    /// <summary>Gets what the user can do about an account that is used up, or an empty string.</summary>
    public string UsageAdvice { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the model.</summary>
    public string? Model { get; set => Change(ref field, value); }

    /// <summary>Gets or sets the effort.</summary>
    public string? Effort { get; set => Change(ref field, value); }

    /// <summary>Gets or sets what the agent may do without asking.</summary>
    public PermissionLevel Permission { get; set => Change(ref field, value); }

    /// <summary>Gets or sets the folder on the host.</summary>
    public string WorkingDirectory
    {
        get;
        set
        {
            Change(ref field, value ?? string.Empty);
            Raise(nameof(HasFolder));
        }
    } = string.Empty;

    /// <summary>Gets a value indicating whether the user chose another folder than the one from the host's setup.</summary>
    public bool HasFolder => WorkingDirectory.Length > 0;

    /// <summary>Gets or sets the standing instructions.</summary>
    public string Instructions { get; set => Change(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets or sets a value indicating whether orchestrators may give it work.</summary>
    public bool IsWorker
    {
        get;
        set
        {
            Change(ref field, value);
            Raise(nameof(IsIdle));
        }
    }

    /// <summary>Gets or sets its place among the orchestrators, or zero.</summary>
    public int Rank
    {
        get;
        set
        {
            Change(ref field, value);
            Raise(nameof(RankText));
            Raise(nameof(IsOrchestrator));
            Raise(nameof(IsFirst));
            Raise(nameof(IsIdle));
        }
    }

    /// <summary>Gets its place among the orchestrators in words.</summary>
    public string RankText => Rank > 0 ? Rank.ToString(CultureInfo.InvariantCulture) : "–";

    /// <summary>Gets a value indicating whether it may lead.</summary>
    public bool IsOrchestrator => Rank > 0;

    /// <summary>Gets a value indicating whether the node leads every task.</summary>
    public bool IsFirst => Rank == 1;

    /// <summary>Gets a value indicating whether the grid does not use the node.</summary>
    public bool IsIdle => !IsWorker && !IsOrchestrator;

    /// <summary>Gets a value indicating whether it can take work now.</summary>
    public bool IsReady => Tone is Tone.Good;

    /// <summary>Describes it for a screen reader, which reads the items of a list this way.</summary>
    /// <returns>The words to read.</returns>
    public override string ToString() => $"{Name}, {HostName}, {Summary}";

    /// <summary>Shows the folders of the host, starting with the one that is used now.</summary>
    /// <returns>A task that ends when they are shown.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task BrowseAsync() => Folders?.OpenAsync(WorkingDirectory) ?? Task.CompletedTask;

    /// <summary>Uses the folder that is shown.</summary>
    internal void UseFolder() => WorkingDirectory = Folders is { Folder.Length: > 0 } folders ? folders.Folder : WorkingDirectory;

    /// <summary>Goes back to the folder from the host's setup.</summary>
    internal void ResetFolder() => WorkingDirectory = string.Empty;

    /// <summary>Applies what the host reports about the agent.</summary>
    /// <param name="agent">The agent.</param>
    internal void Update(AgentInstallation agent)
    {
        _isLoading = true;
        _agent = agent;
        var (model, effort) = (Model, Effort);
        Models = [OwnChoice, .. Array.ConvertAll(agent.Models, static item => item.Id)];
        Model = Array.IndexOf(Models, model) >= 0 || agent.Models.Length == 0 ? model : OwnChoice;
        UpdateEfforts(effort);
        _isLoading = false;
        Raise(nameof(Heading));
        Tools.Update(agent);
        ShowState(isOnline: true);
    }

    /// <summary>Shows whether the node can take work.</summary>
    /// <param name="isOnline">Whether its host is connected.</param>
    internal void ShowState(bool isOnline)
    {
        _isOnline = isOnline;
        var now = TimeProvider.System.GetUtcNow();
        var until = _agent.LimitedUntil.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        (Summary, Tone) = _agent switch
        {
            _ when !isOnline => ("Host offline", Tone.Idle),
            { IsUsable: false, Problem: AgentInstallation.Checking } => ("Checking…", Tone.Idle),
            { IsUsable: false } => (_agent.Problem, Tone.Bad),
            _ when _agent.IsAvailable(now) => (Model == OwnChoice || Model is null ? "Default model" : Model, Tone.Good),
            { Account: AccountState.NoCredits } => ("Out of credits", Tone.Bad),
            { Account: AccountState.UsedUpForNow } => ($"No usage left, next try {until}", Tone.Warning),
            _ => ($"No usage left until {until}", Tone.Warning),
        };
        IsUsedUp = isOnline && _agent.IsUsable && !_agent.IsAvailable(now);
        IsRefilling = IsUsedUp && _agent.Account != AccountState.NoCredits;
        UsageAdvice = _agent.Account switch
        {
            _ when !IsUsedUp => string.Empty,
            AccountState.NoCredits => $"The account of this agent is out of credits or over its spend limit. Top it up, and then choose Use again. AgentGrid tries it again at {until}.",
            AccountState.UsedUpForNow => $"The account of this agent has no usage left, and the agent did not say until when. AgentGrid tries it again at {until}. {Early}",
            _ => $"The account of this agent has no usage left until {until}. It gets no work until then. {(CanUseAgain ? Early : string.Empty)}",
        };
        Raise(nameof(CanUseAgain));
        Raise(nameof(Label));
        Raise(nameof(IsReady));
    }

    /// <summary>Tells the host that the account has usage again.</summary>
    internal void UseAgain() => _ = Link?.UseAgain(InstallationId);

    /// <summary>Creates the profile a task uses.</summary>
    /// <returns>The profile.</returns>
    internal NodeProfile ToProfile()
    {
        var setup = ToSetup();
        return new(HostId, _agent.Id, _agent.Name, setup.Model, setup.Effort, Permission, WorkingDirectory, Instructions);
    }

    /// <summary>Creates what the master remembers.</summary>
    /// <returns>How the grid uses the node.</returns>
    internal NodeSetup ToSetup() =>
        new(HostId, _agent.Id, ToValue(Model), ToValue(Effort), Permission, WorkingDirectory, Instructions, IsWorker, Rank);

    /// <summary>Converts a choice to a value.</summary>
    /// <param name="choice">The choice.</param>
    /// <returns>The value, or an empty string for the agent's own choice.</returns>
    private static string ToValue(string? choice) => choice is null or OwnChoice ? string.Empty : choice;

    /// <summary>Lists the efforts of the chosen model.</summary>
    /// <param name="effort">The effort to keep when the model has it.</param>
    private void UpdateEfforts(string? effort)
    {
        var model = Array.Find(_agent.Models, item => item.Id == Model) ?? Array.Find(_agent.Models, static item => item.IsDefault);
        Efforts = [OwnChoice, .. model?.Efforts ?? []];
        Effort = Array.IndexOf(Efforts, effort) >= 0 || model is null ? effort : OwnChoice;
    }

    /// <summary>Changes a value and saves it.</summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="field">The value.</param>
    /// <param name="value">The new value.</param>
    /// <param name="name">The property.</param>
    private void Change<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (!Set(ref field, value, name) || _isLoading)
        {
            return;
        }

        if (name == nameof(Model))
        {
            _isLoading = true;
            UpdateEfforts(Effort);
            _isLoading = false;
            ShowState(_isOnline);
        }

        _onChanged();
    }
}
