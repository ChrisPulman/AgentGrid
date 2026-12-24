// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Looks through the folders of a host.</summary>
internal class FolderBrowserViewModel : ViewModel
{
    /// <summary>The number of the last question. A slow answer to an older one is not shown.</summary>
    private int _turn;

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
        protected set => Set(ref field, value);
    } = [];

    /// <summary>Gets what happens or went wrong.</summary>
    public string Message
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Gets a value indicating whether a host is at work.</summary>
    public bool IsBusy
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    }

    /// <summary>Gets or sets the connection to the host, or <see langword="null"/> when none is chosen.</summary>
    protected NodeLink? Link { get; set; }

    /// <summary>Gets the number of the last question.</summary>
    protected int Turn => _turn;

    /// <summary>Goes to the folder the user typed.</summary>
    /// <returns>A task that ends when the folder is shown.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task GoAsync() => BrowseAsync(Folder);

    /// <summary>Goes to a folder of the list.</summary>
    /// <param name="entry">The folder.</param>
    /// <returns>A task that ends when the folder is shown.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task EnterAsync(FolderEntry entry) => BrowseAsync(entry.Path);

    /// <summary>Shows a folder of the host.</summary>
    /// <param name="folder">The folder, or an empty string for the host's default folder.</param>
    /// <returns>Whether it is shown. The user may have gone elsewhere in the meantime.</returns>
    protected async Task<bool> BrowseAsync(string folder)
    {
        var work = RunAsync(new(ProjectAction.Browse, folder));
        var turn = _turn;
        if (await work is not { } answer || turn != _turn)
        {
            return false;
        }

        (Folder, Entries) = (answer.Folder, answer.Entries);
        return true;
    }

    /// <summary>Asks the host.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The answer, or <see langword="null"/> when it did not work.</returns>
    protected async Task<ProjectAnswer?> RunAsync(ProjectCommand command)
    {
        if (Link is not { } link)
        {
            Message = "Choose a host first.";
            return null;
        }

        _turn++;
        var turn = _turn;
        IsBusy = true;
        ProjectAnswer? answer = null;
        string problem;
        try
        {
            answer = await HostCalls.RunProjectAsync(link, command, CancellationToken.None);
            problem = answer.Problem;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            problem = exception.Message;
        }

        if (turn == _turn)
        {
            IsBusy = false;
        }

        // The user may look at folders while a project is cloned, and still has to hear when that fails.
        if (turn == _turn || (problem.Length > 0 && command.Action != ProjectAction.Browse))
        {
            Message = problem;
        }

        return problem.Length == 0 ? answer : null;
    }
}
