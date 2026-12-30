// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Repositories;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Adds projects: a folder that a host has, or a repository to clone.</summary>
/// <param name="owner">The hosts.</param>
/// <param name="add">Opens the new project.</param>
internal sealed class ProjectFinderViewModel(IProjectOwner owner, Action<ProjectInfo> add) : FolderBrowserViewModel
{
    /// <summary>Gets the owner of the hosts.</summary>
    public IProjectOwner Owner => owner;

    /// <summary>Gets or sets the host to look at.</summary>
    public HostViewModel? Host
    {
        get;
        set
        {
            if (!Set(ref field, value) || value is null)
            {
                return;
            }

            Link = value.Link;
            _ = BrowseAsync(string.Empty);
        }
    }

    /// <summary>Gets or sets the address of a repository to clone.</summary>
    public string Address
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => Set(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>Gets or sets what to do when a project was opened.</summary>
    internal Action OnAdded { get; set; } = static () => { };

    /// <summary>Gets or sets the action that opens the signed-in repository catalog.</summary>
    internal Action OnRepositories { get; set; } = static () => { };

    /// <summary>Opens the catalog in a window owned by the Master.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void BrowseRepositories() => OnRepositories();

    /// <summary>Registers a successful local clone independently of the last selected remote node.</summary>
    /// <param name="repository">Signed-in repository selection.</param>
    /// <param name="folder">Completed local checkout.</param>
    /// <exception cref="InvalidOperationException">The local host is unavailable.</exception>
    internal void AddClone(HostedRepository repository, string folder)
    {
        foreach (var host in owner.Hosts)
        {
            if (!host.IsLocal)
            {
                continue;
            }

            add(new(Guid.NewGuid(), repository.Name, repository.Url.AbsoluteUri, [new(host.Saved.Id, folder)]));
            OnAdded();
            return;
        }

        throw new InvalidOperationException($"Cloned into {folder}. Reconnect this computer and open that folder.");
    }

    /// <summary>Starts with the first host that answers.</summary>
    internal void Open()
    {
        foreach (var host in owner.Hosts)
        {
            Host = Host is null && host.IsOnline ? host : Host;
        }

        Message = Host is null ? "No computer is online. Connect a node in Settings, then reopen the project picker." : string.Empty;
    }

    /// <summary>Opens the folder as a project.</summary>
    /// <returns>A task that ends when the project is open.</returns>
    internal async Task UseFolderAsync()
    {
        var host = Host;
        if (await RunAsync(new(ProjectAction.Read, Folder)) is { } answer && host is not null)
        {
            Add(host, answer);
        }
    }

    /// <summary>Clones the repository into the folder and opens it.</summary>
    /// <returns>A task that ends when the project is open.</returns>
    internal async Task CloneAsync()
    {
        if (string.IsNullOrWhiteSpace(Address))
        {
            Message = "Enter the address of the repository first.";
            return;
        }

        // The user may look at another host in the meantime.
        var host = Host;
        Message = "Cloning…";
        if (await RunAsync(new(ProjectAction.Clone, Folder) { Name = Address.Trim() }) is not { } answer || host is null)
        {
            return;
        }

        Address = string.Empty;
        Add(host, answer);
    }

    /// <summary>Opens a project.</summary>
    /// <param name="host">The host that has it.</param>
    /// <param name="answer">What the host says about it.</param>
    private void Add(HostViewModel host, ProjectAnswer answer)
    {
        var name = Path.GetFileName(answer.Folder.TrimEnd('/', '\\').Replace('\\', '/'));
        add(new(Guid.NewGuid(), name.Length > 0 ? name : answer.Folder, answer.State?.Remote ?? string.Empty, [new(host.Saved.Id, answer.Folder)]));
        Message = $"{name} is open.";
        OnAdded();
    }
}
