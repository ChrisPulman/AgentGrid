// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Adds projects: a folder that a host has, or a repository to clone.</summary>
/// <param name="owner">The hosts.</param>
/// <param name="add">Opens the new project.</param>
internal sealed class ProjectFinderViewModel(IProjectOwner owner, Action<ProjectInfo> add) : ViewModel
{
    /// <summary>Gets the owner of the hosts.</summary>
    public IProjectOwner Owner => owner;

    /// <summary>Gets or sets the host to look at.</summary>
    public HostViewModel? Host
    {
        get;
        set
        {
            if (Set(ref field, value) && value is not null)
            {
                _ = BrowseAsync(string.Empty);
            }
        }
    }

    /// <summary>Gets or sets the folder.</summary>
    public string Folder
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => Set(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>Gets the folders inside the folder.</summary>
    public FolderEntry[] Entries
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = [];

    /// <summary>Gets or sets the folder the user goes to.</summary>
    public FolderEntry? Entry
    {
        get;
        set
        {
            if (Set(ref field, value) && value is not null)
            {
                _ = BrowseAsync(value.Path);
            }
        }
    }

    /// <summary>Gets or sets the address of a repository to clone.</summary>
    public string Address
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => Set(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>Gets what happens or went wrong.</summary>
    public string Message
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Gets a value indicating whether a host is at work.</summary>
    public bool IsBusy
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    }

    /// <summary>Starts with the first host that answers.</summary>
    internal void Open()
    {
        foreach (var host in owner.Hosts)
        {
            Host = Host is null && host.IsOnline ? host : Host;
        }

        Message = Host is null ? "No host is online." : string.Empty;
    }

    /// <summary>Goes to the folder the user typed.</summary>
    /// <returns>A task that ends when the folder is shown.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task GoAsync() => BrowseAsync(Folder);

    /// <summary>Opens the folder as a project.</summary>
    /// <returns>A task that ends when the project is open.</returns>
    internal async Task UseFolderAsync()
    {
        if (await RunAsync(new(ProjectAction.Read, Folder)) is { } answer)
        {
            Add(answer);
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

        Message = "Cloning…";
        if (await RunAsync(new(ProjectAction.Clone, Folder) { Name = Address.Trim() }) is not { } answer)
        {
            return;
        }

        Address = string.Empty;
        Add(answer);
    }

    /// <summary>Shows a folder of the host.</summary>
    /// <param name="folder">The folder, or an empty string for the host's default folder.</param>
    /// <returns>A task that ends when it is shown.</returns>
    private async Task BrowseAsync(string folder)
    {
        if (await RunAsync(new(ProjectAction.Browse, folder)) is not { } answer)
        {
            return;
        }

        Folder = answer.Folder;
        Entries = answer.Entries;
    }

    /// <summary>Opens a project.</summary>
    /// <param name="answer">What the host says about it.</param>
    private void Add(ProjectAnswer answer)
    {
        var name = Path.GetFileName(answer.Folder.TrimEnd('/', '\\').Replace('\\', '/'));
        add(new(Guid.NewGuid(), name.Length > 0 ? name : answer.Folder, answer.State?.Remote ?? string.Empty, [new(Host!.Saved.Id, answer.Folder)]));
        Message = $"{name} is open.";
    }

    /// <summary>Asks the host.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The answer, or <see langword="null"/> when it did not work.</returns>
    private async Task<ProjectAnswer?> RunAsync(ProjectCommand command)
    {
        if (Host is not { } host)
        {
            Message = "Choose a host first.";
            return null;
        }

        IsBusy = true;
        try
        {
            var answer = await HostCalls.RunProjectAsync(host.Link, command, CancellationToken.None);
            Message = answer.Problem;
            return answer.Problem.Length == 0 ? answer : null;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            Message = exception.Message;
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
