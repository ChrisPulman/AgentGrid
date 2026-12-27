// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a newer version of a node's agent, and installs it on the computer of the node.</summary>
internal sealed class AgentUpdateViewModel : ViewModel
{
    /// <summary>How often the time of an update is shown.</summary>
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    /// <summary>What the host publishes about the agent.</summary>
    private AgentInstallation _agent = new(string.Empty, default, string.Empty, string.Empty, string.Empty, [], default);

    /// <summary>How the last update went, or an empty string when nobody has to know that any more.</summary>
    private string _result = string.Empty;

    /// <summary>The version that this was about.</summary>
    private string _version = string.Empty;

    /// <summary>Whether the host is connected.</summary>
    private bool _isOnline;

    /// <summary>Gets a value indicating whether there is a newer version.</summary>
    public bool IsOutdated => _agent.NewVersion.Length > 0;

    /// <summary>Gets a value indicating whether there is something to say.</summary>
    public bool IsShown => Text.Length > 0;

    /// <summary>Gets a value indicating whether the newer version can be installed from here.</summary>
    public bool CanUpdate => IsOutdated && _isOnline && !IsBusy && _agent.UpdateCommand.Length > 0;

    /// <summary>Gets a value indicating whether it is being installed.</summary>
    public bool IsBusy { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the last attempt did not work.</summary>
    public bool HasFailed { get; private set => Set(ref field, value); }

    /// <summary>Gets what the button does.</summary>
    public string Action => HasFailed ? "Try again" : "Update";

    /// <summary>Gets what runs on the computer of the node.</summary>
    public string Tip => $"Runs {_agent.UpdateCommand} on {HostName}";

    /// <summary>Gets which version there is, how far the update is, or how it went.</summary>
    public string Text { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the connection to the computer of the node.</summary>
    internal NodeLink? Link { get; set; }

    /// <summary>Gets or sets the name of that computer.</summary>
    internal string HostName
    {
        get;
        set
        {
            field = value;
            Show(_agent, _isOnline);
        }
    } = string.Empty;

    /// <summary>Installs the newer version.</summary>
    /// <returns>A task that ends with the update.</returns>
    internal async Task UpdateAsync()
    {
        if (!CanUpdate || Link is not { } link)
        {
            return;
        }

        var start = Stopwatch.GetTimestamp();
        (_version, _result, HasFailed, IsBusy) = (_agent.NewVersion, string.Empty, false, true);
        try
        {
            var work = HostCalls.UpdateAgentAsync(link, _agent.Id, CancellationToken.None);
            while (!work.IsCompleted)
            {
                Text = $"Updating {_agent.Name} for {Stopwatch.GetElapsedTime(start).ToString(@"m\:ss", CultureInfo.InvariantCulture)}. This can take a few minutes, and you can go on working.";
                Raise();
                _ = await Task.WhenAny(work, Task.Delay(Interval));
            }

            _result = await work;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            HasFailed = true;
            var reason = exception.Message == HostCalls.UnknownCall ? $"AgentGrid on {HostName} is too old to update agents." : exception.Message;
            _result = $"{reason} You can also do it yourself. Open a terminal on {HostName} and run: {_agent.UpdateCommand}";
        }

        IsBusy = false;
        Show(_agent, _isOnline);
    }

    /// <summary>Shows what the host reports.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="isOnline">Whether its host is connected.</param>
    internal void Show(AgentInstallation agent, bool isOnline)
    {
        (_agent, _isOnline) = (agent, isOnline);
        if (IsBusy)
        {
            return;
        }

        if (IsOutdated && agent.NewVersion != _version)
        {
            // The last attempt was about another version.
            (_version, _result, HasFailed) = (agent.NewVersion, string.Empty, false);
        }

        Text = _result.Length > 0 ? _result : Describe();
        Raise();
    }

    /// <summary>Describes the newer version.</summary>
    /// <returns>The words, or an empty string when the agent is up to date or nobody knows.</returns>
    private string Describe()
    {
        if (!IsOutdated)
        {
            return string.Empty;
        }

        var news = $"{_agent.Name} is out of date. Version {_agent.NewVersion} is available. A newer version can have more models and efforts.";
        return _agent.UpdateCommand.Length > 0 ? news : $"{news} AgentGrid cannot install it on {HostName}. Update it there in the way it was installed.";
    }

    /// <summary>Reports the values that follow from others.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Raise()
    {
        Raise(nameof(IsOutdated));
        Raise(nameof(IsShown));
        Raise(nameof(CanUpdate));
        Raise(nameof(Action));
        Raise(nameof(Tip));
    }
}
