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
internal sealed partial class NodeViewModel : ViewModel
{
    /// <summary>What to do when the user does not wait for the reset.</summary>
    private const string Early = "If you top it up earlier, choose Use again.";

    /// <summary>Tells the master to save.</summary>
    private readonly Action _onChanged;

    /// <summary>The agent.</summary>
    private AgentInstallation _agent;

    /// <summary>The chosen model, or an empty string for the agent's own choice.</summary>
    private string _model;

    /// <summary>The chosen effort, or an empty string for the agent's own choice.</summary>
    private string _effort;

    /// <summary>The optional user-selected lower-cost model.</summary>
    private string _economyModel;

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
        _availability = setup.Availability;
        Permission = setup.Permission;
        CloudPlatform = setup.CloudPlatform;
        WorkingDirectory = setup.WorkingDirectory;
        Instructions = setup.Instructions;
        IsWorker = setup.IsWorker;
        IsUltracode = setup.IsUltracode;
        Rank = setup.Rank;
        (_model, _effort) = (setup.Model, setup.Effort);
        _economyModel = setup.EconomyModel;
        _isLoading = false;
        Update(agent);
    }

    /// <summary>Gets the access levels.</summary>
    public static PermissionLevel[] Permissions { get; } = [PermissionLevel.ReadOnly, PermissionLevel.Supervised, PermissionLevel.AutoEdit, PermissionLevel.Full];

    /// <summary>Gets the host.</summary>
    public Guid HostId { get; }

    /// <summary>Gets what the host publishes about the agent.</summary>
    public AgentInstallation Agent => _agent;

    /// <summary>Gets when the Master last received provider telemetry for this installation.</summary>
    public DateTimeOffset ObservedAt { get; private set; } = TimeProvider.System.GetUtcNow();

    /// <summary>Gets the skills and MCP servers.</summary>
    public ToolListViewModel Tools { get; } = new();

    /// <summary>Gets the folders of the host.</summary>
    public NodeFolderViewModel? Folders { get; init; }

    /// <summary>Gets the connection to its host.</summary>
    public NodeLink? Link { get => News.Link; init => News.Link = value; }

    /// <summary>Gets the agent's identifier on the host.</summary>
    public string InstallationId => _agent.Id;

    /// <summary>Gets the agent's name.</summary>
    public string Name => _agent.Name;

    /// <summary>Gets the operating system on which the agent executes.</summary>
    public string Platform => ExecutionPlatform.Resolve(Link?.Platform ?? string.Empty, _agent, CloudPlatform);

    /// <summary>Gets whether this agent executes in the cloud.</summary>
    public bool IsHosted => _agent.IsHosted || Link?.IsCloudHost == true;

    /// <summary>Gets whether this node is enabled to work or orchestrate.</summary>
    public bool IsEnabledForWork => !IsIdle;

    /// <summary>Gets the name of the node and its host.</summary>
    public string FullName => string.IsNullOrWhiteSpace(HostName) ? _agent.Name : $"{_agent.Name} on {HostName}";

    /// <summary>Gets or sets the name of its host.</summary>
    public string HostName
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            News.HostName = value;
            Raise(nameof(FullName));
            Raise(nameof(PermissionNote));
        }
    } = string.Empty;

    /// <summary>Gets the name and version of the agent.</summary>
    public string Heading => $"{_agent.Name} {_agent.Version}";

    /// <summary>Gets the models to choose from.</summary>
    public Choice[] Models { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets a value indicating whether this provider offers a distinct alternative.</summary>
    public bool HasEconomyModels => EconomyModels.Length > 1;

    /// <summary>Gets the available alternatives, starting with Off.</summary>
    public Choice[] EconomyModels { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the user-selected lower-cost alternative.</summary>
    public Choice? EconomyModel
    {
        get;
        set
        {
            if (value is null || value.Value == _economyModel)
            {
                _ = Set(ref field, value);
                return;
            }

            _economyModel = Array.Exists(EconomyModels, item => item.Value == value.Value) ? value.Value : string.Empty;
            Change(ref field, Array.Find(EconomyModels, item => item.Value == _economyModel));
        }
    }

    /// <summary>Gets the efforts to choose from.</summary>
    public Choice[] Efforts { get; private set => Set(ref field, value); } = [];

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

    /// <summary>Gets the orchestrator's worker label for the selected task.</summary>
    public string ActivityLabel
    {
        get;
        internal set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(Label));
            }
        }
    } = string.Empty;

    /// <summary>Gets the name and the state, for a screen reader.</summary>
    public string Label
    {
        get
        {
            var name = $"{(ActivityLabel.Length > 0 ? $"{ActivityLabel}, {Name}" : Name)}, {Platform}{(IsHosted ? ", cloud hosted" : string.Empty)}";
            return Usage is { IsShown: true, IsKnown: true } ? $"{name}, {Summary}, {Usage.Percent}% used" : $"{name}, {Summary}";
        }
    }

    /// <summary>Gets how much of its limits the account has used.</summary>
    public UsageViewModel Usage { get; } = new();

    /// <summary>Gets what the user can do about an account that is used up, or an empty string.</summary>
    public string UsageAdvice { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the newer version of the agent.</summary>
    public AgentUpdateViewModel News { get; } = new();

    /// <summary>Gets or sets the model.</summary>
    public Choice? Model
    {
        get;
        set
        {
            // The box empties itself for a moment when it shows another node or gets another list. That is no choice of the user.
            if (value is null || value.Value == _model)
            {
                _ = Set(ref field, value);
                return;
            }

            _model = value.Value;
            Change(ref field, value);
        }
    }

    /// <summary>Gets or sets the effort.</summary>
    public Choice? Effort
    {
        get;
        set
        {
            if (value is null || value.Value == _effort)
            {
                _ = Set(ref field, value);
                return;
            }

            _effort = value.Value;
            Change(ref field, value);
        }
    }

    /// <summary>Gets or sets a value indicating whether the agent plans big tasks and runs a whole workflow of agents for them.</summary>
    public bool IsUltracode { get; set => Change(ref field, value); }

    /// <summary>Gets a value indicating whether the model can do that.</summary>
    public bool HasUltracode { get; private set => Set(ref field, value); }

    /// <summary>Gets or sets what the agent may do without asking.</summary>
    public PermissionLevel Permission { get; set => Change(ref field, value); }

    /// <summary>Gets or sets the most access that the owner of the host allows.</summary>
    public PermissionLevel MaxPermission
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(PermissionNote));
            }
        }
    } = PermissionLevel.Full;

    /// <summary>Gets what the user has to know about the access, or an empty string.</summary>
    public string PermissionNote => Permission > MaxPermission ? $"{HostName} allows at most {MaxPermission}, so the agent works with that. Its owner can change it there." : string.Empty;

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
            Raise(nameof(IsEnabledForWork));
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
            Raise(nameof(IsEnabledForWork));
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
        var previousPrimary = NodeChoices.Find(_agent.Models, _model);
        _agent = agent;
        var primary = NodeChoices.Find(agent.Models, _model);
        if (previousPrimary is not null && primary is not null && !primary.Is(previousPrimary.FullId.Length > 0 ? previousPrimary.FullId : previousPrimary.Id))
        {
            _economyModel = string.Empty;
        }

        ObservedAt = TimeProvider.System.GetUtcNow();
        _model = NodeChoices.Normalize(agent.Models, _model);
        Models = NodeChoices.ListModels(agent.Models, _model);
        Model = Array.Find(Models, item => item.Value == _model);
        UpdateEconomyModels();
        UpdateEfforts();
        _isLoading = false;
        Raise(nameof(Heading));
        Raise(nameof(Platform));
        Raise(nameof(IsHosted));
        Raise(nameof(CanChooseRunner));
        Tools.Update(agent);
        ShowState(isOnline: true);
    }

    /// <summary>Refreshes the execution platform after the host identity arrives.</summary>
    internal void RefreshPlatform()
    {
        Raise(nameof(IsHosted));
        Raise(nameof(Platform));
        Raise(nameof(Label));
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
            { IsUsable: false, Problem: AgentInstallation.Updating } => ("Updating…", Tone.Idle),
            { IsUsable: false } => (_agent.Problem, Tone.Bad),
            _ when _availability is not null && _availability.AvailableUntil(now) is null => ("Outside available hours", Tone.Idle),
            _ when _agent.IsAvailable(now) => (DescribeChoice(), Tone.Good),
            { Account: AccountState.NoCredits } => ("Out of credits", Tone.Bad),
            { Account: AccountState.UsedUpForNow } => ($"No usage left, next try {until}", Tone.Warning),
            _ => ($"No usage left until {until}", Tone.Warning),
        };
        RefreshAvailability();
        Usage.Update(_agent, isOnline, now);
        News.Show(_agent, isOnline);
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
        // An effort that the model does not have would only fail.
        var model = NodeChoices.Find(_agent.Models, _model);
        var effort = model is null || model.Efforts.Contains(_effort) ? _effort : string.Empty;
        var permission = Permission > MaxPermission ? MaxPermission : Permission;
        return new(HostId, _agent.Id, _agent.Name, _model, effort, permission, WorkingDirectory, Instructions)
        { IsUltracode = IsUltracode && HasUltracode, CloudPlatform = CloudPlatform, Availability = _availability, EconomyModel = _economyModel };
    }

    /// <summary>Creates the profile for a short question. The agent only reads, and does not think longer than it has to.</summary>
    /// <param name="folder">The folder to work in.</param>
    /// <returns>The profile.</returns>
    internal NodeProfile ToReader(string folder)
    {
        const string Quick = "low";
        var model = NodeChoices.Find(_agent.Models, _model);
        return new(HostId, _agent.Id, _agent.Name, _model, model?.Efforts.Contains(Quick) == true ? Quick : string.Empty, PermissionLevel.ReadOnly, folder, string.Empty)
        { Availability = _availability };
    }

    /// <summary>Creates what the master remembers.</summary>
    /// <returns>How the grid uses the node.</returns>
    internal NodeSetup ToSetup() =>
        new(HostId, _agent.Id, _model, _effort, Permission, WorkingDirectory, Instructions, IsWorker, Rank)
        { IsUltracode = IsUltracode, CloudPlatform = CloudPlatform, Availability = _availability, EconomyModel = _economyModel };

    /// <summary>Describes what the user has chosen.</summary>
    /// <returns>The words.</returns>
    private string DescribeChoice()
    {
        var model = NodeChoices.Find(_agent.Models, _model);
        var name = _model.Length > 0 ? Model?.Name ?? _model : "Default model";
        var effort = _effort.Length > 0 && model?.Efforts.Contains(_effort) != false ? $", {NodeChoices.NameEffort(_effort).ToLowerInvariant()} effort" : string.Empty;
        return $"{name}{effort}{(IsUltracode && HasUltracode ? ", Ultracode" : string.Empty)}";
    }

    /// <summary>Offers only currently advertised alternatives to a known primary model.</summary>
    private void UpdateEconomyModels()
    {
        var primary = NodeChoices.Find(_agent.Models, _model);
        List<Choice> choices = [new(string.Empty, "Off", "Always use the primary model.")];
        if (primary is not null && primary.Id != "default")
        {
            foreach (var model in _agent.Models)
            {
                var value = NodeChoices.Normalize(_agent.Models, model.Id);
                if (model.Id != "default" && !primary.Is(value) && !model.Is(primary.Id) && !choices.Exists(choice => choice.Value == value))
                {
                    choices.Add(new(value, model.Name, model.Description));
                }
            }
        }

        EconomyModels = [.. choices];
        Raise(nameof(HasEconomyModels));
        var normalized = NodeChoices.Normalize(_agent.Models, _economyModel);
        _economyModel = choices.Exists(choice => choice.Value == normalized) ? normalized : string.Empty;
        EconomyModel = Array.Find(EconomyModels, choice => choice.Value == _economyModel);
    }

    /// <summary>Lists the efforts of the chosen model.</summary>
    private void UpdateEfforts()
    {
        var model = NodeChoices.Find(_agent.Models, _model);
        HasUltracode = model?.HasUltracode == true;
        Efforts = NodeChoices.ListEfforts(model, _effort);
        Effort = Array.Find(Efforts, item => item.Value == _effort);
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
            // The new model may not have the effort of the last one.
            _isLoading = true;
            _effort = NodeChoices.Find(_agent.Models, _model)?.Efforts.Contains(_effort) == false ? string.Empty : _effort;
            _economyModel = string.Empty;
            UpdateEconomyModels();
            UpdateEfforts();
            _isLoading = false;
        }

        ShowState(_isOnline);
        Raise(nameof(PermissionNote));
        _onChanged();
    }
}
