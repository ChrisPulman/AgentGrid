// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Updates;

namespace AgentGrid.App.ViewModels;

/// <summary>Tells the user that another version of this program is ready, which a master has brought or somebody has installed.</summary>
/// <param name="host">This computer, or <see langword="null"/> when it has no node.</param>
/// <param name="local">This computer's node, or <see langword="null"/> when it has none.</param>
/// <param name="restart">Starts this program again.</param>
internal sealed class OwnUpdateViewModel(HostUpdateViewModel? host, LocalNode? local, ProgramRestart restart) : ViewModel
{
    /// <summary>Heading for a pending install or restart.</summary>
    private const string ReadyHeading = "Update ready";

    /// <summary>The button that starts the program again.</summary>
    private const string RestartAction = "Restart now";

    /// <summary>Gets a value indicating whether there is something to say.</summary>
    public bool IsShown { get; private set => Set(ref field, value); }

    /// <summary>Gets the current update step for the dialog and sidebar.</summary>
    public string Heading { get; private set => Set(ref field, value); } = ReadyHeading;

    /// <summary>Gets what there is to say.</summary>
    public string Text { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets what the button does.</summary>
    public string Action { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets a value indicating whether the next step is a restart.</summary>
    public bool IsRestart => Action == RestartAction;

    /// <summary>Gets a value indicating whether the user can go on.</summary>
    public bool IsReady
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = true;

    /// <summary>Gets whether the update has an available user action.</summary>
    private bool CanContinue => IsReady && Action.Length > 0;

    /// <summary>Shows what is ready.</summary>
    internal void Refresh()
    {
        Heading = ReadyHeading;
        var status = host?.Status ?? UpdateStatus.None;
        var version = ProgramVersion.Shorten(status.Version);
        (Text, Action) = status.State switch
        {
            _ when restart.IsAsked => ("AgentGrid starts again as soon as the node of this computer is ready and nothing new waits in your prompt.", RestartAction),
            _ when restart.IsReplaced => ("Another version of AgentGrid is installed. It starts when you have not used this window for a while.", RestartAction),
            UpdateState.Asking => ($"AgentGrid {version} is ready to be installed.", "Install"),
            UpdateState.Waiting when local is not null && status.Problem.Length == 0 =>
                local.IsEmbedded
                    ? ($"AgentGrid {version} is ready. Automatic installation waits for local work to finish and five minutes of inactivity with no draft. Paused tasks stay paused.", RestartAction)
                    : ($"AgentGrid {version} is ready on the local node. It installs automatically when the node is idle. Paused tasks stay paused.", "Install now"),
            UpdateState.Installing when local is not null => ($"Installing AgentGrid {version}. Wait for the local node to restart.", string.Empty),
            _ => (string.Empty, string.Empty),
        };
        Raise(nameof(IsRestart));
        IsShown = Text.Length > 0;
    }

    /// <summary>Goes on with the other version. Agents that work on this computer stop for it.</summary>
    /// <returns>A task that ends when the program starts again, or shows why it does not.</returns>
    internal async Task ContinueAsync()
    {
        if (!CanContinue)
        {
            return;
        }

        if (restart.IsReplaced || host is null || local is null)
        {
            restart.Ask();
            IsReady = false;
            Refresh();
            return;
        }

        IsReady = false;
        Heading = "Contacting the local node…";
        var status = await host.OfferAsync(UpdateWish.Approve | UpdateWish.Now);
        if (status is null)
        {
            Heading = "Update request failed";
            Text = $"{host.Text} Check that the local node is running, then try again.";
        }
        else if (status.State == UpdateState.Asking)
        {
            // The program folder belongs to an administrator, so Windows asks for one.
            var (isDone, text) = await local.RunProgram(["update"]);
            if (isDone && restart.IsReplaced)
            {
                restart.Ask();
                Refresh();
                return;
            }

            Heading = isDone ? ReadyHeading : "Installation did not finish";
            Text = text;
        }
        else
        {
            Refresh();
        }

        IsReady = true;
    }
}
