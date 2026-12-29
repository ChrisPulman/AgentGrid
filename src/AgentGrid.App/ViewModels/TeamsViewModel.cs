// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Teams;

namespace AgentGrid.App.ViewModels;

/// <summary>Session-only Teams relay configuration and explicit project authorization.</summary>
/// <param name="host">Master operations.</param>
internal sealed partial class TeamsViewModel(ITeamsHost host) : ViewModel, IDisposable
{
    /// <summary>Active session connection.</summary>
    private TeamsConnection? _connection;

    /// <summary>Gets or sets Url for this session.</summary>
    public string Url { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets Key for this session.</summary>
    public string Key { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets Tenant for this session.</summary>
    public string Tenant { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets User for this session.</summary>
    public string User { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets guidance when there is no project to authorize.</summary>
    public string ProjectHint => Projects.Length == 0 ? "Add a project in AgentGrid first" : "Select a project";

    /// <summary>Gets Projects for this session.</summary>
    public TeamsProject[] Projects => host.Projects();

    /// <summary>Gets or sets Project for this session.</summary>
    public TeamsProject? Project { get; set => Set(ref field, value); }

    /// <summary>Gets or sets Start for this session.</summary>
    public bool Start { get; set => Set(ref field, value); }

    /// <summary>Gets or sets Steer for this session.</summary>
    public bool Steer { get; set => Set(ref field, value); }

    /// <summary>Gets or sets Approve for this session.</summary>
    public bool Approve { get; set => Set(ref field, value); }

    /// <summary>Gets or sets Results for this session.</summary>
    public bool Results { get; set => Set(ref field, value); }

    /// <summary>Gets or sets Memory for this session.</summary>
    public bool Memory { get; set => Set(ref field, value); }

    /// <summary>Gets or sets Channels for this session.</summary>
    public bool Channels { get; set => Set(ref field, value); }

    /// <summary>Gets Grants for this session.</summary>
    public ObservableCollection<TeamsGrantRow> Grants { get; } = [];

    /// <summary>Gets Status for this session.</summary>
    public string Status { get; private set => Set(ref field, value); } = "Disconnected. Configure the relay and add at least one project grant.";

    /// <summary>Gets Connected for this session.</summary>
    public bool Connected { get; private set => Set(ref field, value); }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => Disconnect();

    /// <summary>Validates and adds one explicit user/project permission set.</summary>
    internal void AddGrant()
    {
        if (Connected)
        {
            Status = "Disconnect before changing access grants.";
            return;
        }

        if (!Guid.TryParse(User, out var user) || user == Guid.Empty || Project is not { } project)
        {
            Status = "Choose a project and enter the user's Entra object ID as a non-empty GUID.";
            return;
        }

        if (!HasPermission())
        {
            Status = "Select at least one permission. Channel access alone grants no actions.";
            return;
        }

        var grant = new TeamsGrant(user, project.Id, Start, Steer, Approve, Results, Memory, Channels);
        ReplaceGrant(user, project.Id);

        Grants.Add(new(grant, project.Name));
        Status = "Grant added. Connect when every authorized user and project is listed.";
    }

    /// <summary>Revokes a draft grant before connecting.</summary>
    /// <param name="row">Grant to remove.</param>
    internal void RemoveGrant(TeamsGrantRow row)
    {
        if (!Connected)
        {
            _ = Grants.Remove(row);
        }
    }

    /// <summary>Starts a new relay session using the reviewed grants.</summary>
    internal void Connect()
    {
        if (Connected)
        {
            return;
        }

        if (!Guid.TryParse(Tenant, out var tenant) || tenant == Guid.Empty || Grants.Count == 0)
        {
            Status = "Enter a non-empty tenant GUID and add at least one project grant.";
            return;
        }

        var connection = new TeamsConnection(host, message => Status = message);
        try
        {
            var grants = new TeamsGrant[Grants.Count];
            for (var index = 0; index < grants.Length; index++)
            {
                grants[index] = Grants[index].Grant;
            }

            connection.Connect(Url.Trim(), Key, tenant, grants);
            _connection = connection;
            Connected = true;
            Key = string.Empty;
        }
        catch (ArgumentException)
        {
            connection.Dispose();
            Status = "Check the HTTPS relay URL and credential (at least 32 characters).";
        }
    }

    /// <summary>Ends remote access and clears the credential editor.</summary>
    internal void Disconnect()
    {
        _connection?.Dispose();
        _connection = null;
        Connected = false;
        Key = string.Empty;
        Status = "Disconnected. Remote access has stopped; reconnect requires the relay credential.";
    }

    /// <summary>Checks whether at least one action is authorized.</summary>
    /// <returns>Whether an action is selected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool HasPermission() => Start || Steer || Approve || Results || Memory;

    /// <summary>Replaces a draft for the same user and project.</summary>
    /// <param name="user">Authorized identity.</param>
    /// <param name="project">Project identity.</param>
    private void ReplaceGrant(Guid user, Guid project)
    {
        for (var index = 0; index < Grants.Count; index++)
        {
            var grant = Grants[index].Grant;
            if (grant.User != user || grant.Project != project)
            {
                continue;
            }

            Grants.RemoveAt(index);
            return;
        }
    }
}
