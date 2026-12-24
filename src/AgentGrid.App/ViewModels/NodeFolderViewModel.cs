// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Chooses the folder a node works in without a project. The host has a folder of its own from its setup.</summary>
internal sealed class NodeFolderViewModel : FolderBrowserViewModel
{
    /// <summary>The connection to the host.</summary>
    private readonly NodeLink _link;

    /// <summary>The number of the last question about the folder from the setup.</summary>
    private int _loads;

    /// <summary>Initializes a new instance of the <see cref="NodeFolderViewModel"/> class.</summary>
    /// <param name="link">The connection to the host.</param>
    public NodeFolderViewModel(NodeLink link) => (Link, _link) = (link, link);

    /// <summary>Gets or sets the folder from the setup of the host, or an empty string while it is not known.</summary>
    public string Default
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(Hint));
            }
        }
    } = string.Empty;

    /// <summary>Gets which folder is used when the user chooses none.</summary>
    public string Hint => Default.Length > 0 ? $"{Default} (from the node's setup)" : "The folder from the node's setup";

    /// <summary>Asks the host for the folder of its setup.</summary>
    /// <returns>A task that ends when the folder is known, or the host has not answered.</returns>
    internal async Task LoadAsync()
    {
        _loads++;
        var load = _loads;
        try
        {
            var answer = await HostCalls.RunProjectAsync(_link, new(ProjectAction.Browse, string.Empty), CancellationToken.None);
            Default = load == _loads && answer.Problem.Length == 0 ? answer.Folder : Default;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            // The user did not ask for anything yet, so a host that is offline is no news here.
            Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Shows the folders of the host.</summary>
    /// <param name="folder">The folder to start with, or an empty string for the one from the setup.</param>
    /// <returns>A task that ends when they are shown.</returns>
    internal async Task OpenAsync(string folder)
    {
        // Another node of the host may have shown its folder before.
        (Folder, Entries) = (string.Empty, []);
        var work = BrowseAsync(folder);
        var turn = Turn;
        if (await work || folder.Length == 0 || turn != Turn)
        {
            return;
        }

        // The folder is gone, so the user starts at the one from the setup and still sees why.
        var problem = Message;
        if (await BrowseAsync(string.Empty))
        {
            Message = problem;
        }
    }
}
