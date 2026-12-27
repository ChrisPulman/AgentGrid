// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Client;

namespace AgentGrid.App.ViewModels;

/// <summary>Brings a computer in the cloud back after its maker has paused or replaced it.</summary>
/// <param name="getSaved">Gets what is remembered of the computer.</param>
/// <param name="wake">Sends a message to a session with the command to run there, and returns what went wrong.</param>
internal sealed class HostCloudViewModel(Func<SavedHost> getSaved, Func<string, string, Task<string>> wake) : ViewModel
{
    /// <summary>Gets a value indicating whether the computer is in the cloud.</summary>
    public bool IsCloud => getSaved().Cloud.Length > 0;

    /// <summary>Gets a value indicating whether the computer does not answer, so that it is paused or gone.</summary>
    public bool IsAsleep { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether AgentGrid can wake it up.</summary>
    public bool CanWake => CloudSession.CanWake(getSaved().Cloud);

    /// <summary>Gets the page of the session, or <see langword="null"/>.</summary>
    public Uri? Page => CloudSession.FindPage(getSaved().Cloud);

    /// <summary>Gets a value indicating whether no message is on its way.</summary>
    public bool IsReady { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); } = true;

    /// <summary>Gets what happened, or an empty string.</summary>
    public string Message { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the task that sets the node up again, also in a new session.</summary>
    public string Task => CloudSession.WriteTask(Command);

    /// <summary>Gets the command that runs the node. In a new environment it gets the same identifier, so its settings here stay.</summary>
    private string Command => CloudSession.WriteCommand(getSaved().Id, getSaved().Name);

    /// <summary>Shows whether the computer answers.</summary>
    /// <param name="isOnline">Whether it does.</param>
    internal void Show(bool isOnline)
    {
        IsAsleep = IsCloud && !isOnline;
        Message = isOnline ? string.Empty : Message;
        Raise(nameof(IsCloud));
        Raise(nameof(CanWake));
        Raise(nameof(Page));
    }

    /// <summary>Describes a computer that does not answer.</summary>
    /// <param name="link">What the connection says.</param>
    /// <param name="summary">That in words.</param>
    /// <returns>Better words for one in the cloud, because it is usual there.</returns>
    internal string Describe(LinkStatus link, string summary) =>
        IsAsleep && link.State != LinkState.Refused ? "Asleep, or its environment was replaced. Its work goes to other computers until it is back." : summary;

    /// <summary>Wakes the computer up.</summary>
    /// <returns>A task that ends when its session has the message.</returns>
    internal async Task WakeAsync()
    {
        if (!IsReady || !CanWake)
        {
            return;
        }

        (IsReady, Message) = (false, "Sending a message to the session…");
        try
        {
            var problem = await wake(getSaved().Cloud, Command);
            Message = problem.Length > 0
                ? problem
                : "The session has the message. The node connects by itself in about a minute. "
                    + "When it does not, open the session: a new environment asks for the sign-in and shows a new pairing code.";
        }
        finally
        {
            IsReady = true;
        }
    }
}
