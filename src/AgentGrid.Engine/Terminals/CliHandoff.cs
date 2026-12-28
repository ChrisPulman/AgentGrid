// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Orchestration;
using Porta.Pty;

namespace AgentGrid.Engine.Terminals;

/// <summary>Restores a completed provider session using only its original node account.</summary>
/// <param name="host">Local computer.</param>
/// <param name="tasks">Authoritative task state.</param>
/// <param name="catalog">Local installation directory.</param>
internal sealed class CliHandoff(Guid host, OrchestratorService tasks, AgentCatalog catalog)
{
    /// <summary>Builds native resume arguments without sending a prompt or reusing worker tooling.</summary>
    /// <param name="agent">Original installation.</param>
    /// <param name="request">Verified task and checkout.</param>
    /// <returns>PTY options including the node's account environment.</returns>
    /// <exception cref="InvalidOperationException">Only native local Claude and Codex support handoff.</exception>
    internal static PtyOptions Options(AgentSpec agent, TerminalRequest request)
    {
        if (!Guid.TryParseExact(request.NativeSession, "D", out var id) || id == Guid.Empty || agent.Cloud.Length != 0 || agent.Arguments.Length != 0)
        {
            throw new InvalidOperationException("A native session ID and an unmodified local provider installation are required.");
        }

        string[] arguments = agent.Kind switch
        {
            AgentKind.Codex => ["resume", "--no-alt-screen", request.NativeSession],
            AgentKind.Claude => ["--resume", request.NativeSession],
            _ => throw new InvalidOperationException("Native terminal handoff is available for local Claude Code and Codex."),
        };
        var options = CliLaunch.Options(new(agent.Name, agent.Path, arguments), request);
        options.Environment = new Dictionary<string, string>(agent.Environment, StringComparer.Ordinal);
        return options;
    }

    /// <summary>Checks the original task before exposing its interactive CLI.</summary>
    /// <param name="master">Authenticated Master.</param>
    /// <param name="request">Requested handoff.</param>
    /// <returns>Direct launch options.</returns>
    /// <exception cref="InvalidOperationException">The retained identity cannot safely resume.</exception>
    internal PtyOptions Resolve(string master, TerminalRequest request)
    {
        if (tasks.Find(request.TaskId) is not { IsDone: true } task || task.State.Request.BotId != Guid.Empty
            || !Secrets.AreEqual(task.State.MemoryMaster, master) || task.State.Leader.HostId != host
            || task.State.Session != request.NativeSession || task.State.FindFolder(task.State.Leader) != request.Folder
            || !catalog.TryFind(task.State.Leader.InstallationId, out var agent, out _))
        {
            throw new InvalidOperationException("Choose a finished task owned by this Master on its original computer and checkout.");
        }

        return Options(agent, request);
    }
}
