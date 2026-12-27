// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Engine.Drivers;

/// <summary>Gives tasks to Codex in the cloud of OpenAI through its command line. The agent pushes its work to a branch, from which it gets into the project.</summary>
/// <param name="start">Starts the command line, or <see langword="null"/> for the real one.</param>
internal sealed class CodexCloudDriver(Func<AgentSpec, string, IEnumerable<string>, AgentProcess>? start = null) : IAgentDriver
{
    /// <summary>Starts the command line.</summary>
    private readonly Func<AgentSpec, string, IEnumerable<string>, AgentProcess> _start = start ?? AgentProcess.Start;

    /// <summary>Asks the same account for its models and its usage.</summary>
    private readonly CodexDriver _local = new(start);

    /// <inheritdoc/>
    public AgentKind Kind => AgentKind.Codex;

    /// <inheritdoc/>
    public string CommandName => string.Empty;

    /// <inheritdoc/>
    public bool IsCloud => true;

    /// <inheritdoc/>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken) => _local.ProbeAsync(agent, cancellationToken);

    /// <inheritdoc/>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Task<AccountReport> CheckAccountAsync(AgentSpec agent, CancellationToken cancellationToken) => _local.CheckAccountAsync(agent, cancellationToken);

    /// <inheritdoc/>
    public async Task<RunOutcome> RunAsync(AgentSpec agent, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
    {
        if (CloudRules.Check(request) is { Length: > 0 } problem)
        {
            return RunOutcome.Failure(problem);
        }

        var project = await CloudProject.OpenAsync(request, cancellationToken).ConfigureAwait(false);
        var branch = $"agentgrid/{request.RunId:N}";
        await using var process = _start(agent, request.WorkingDirectory, CreateArguments(agent, request));
        await process.WriteTextAsync(CloudRules.Write(request, WriteNote(request, project, branch)), cancellationToken).ConfigureAwait(false);
        var turn = new CodexCloudTurn(sink, request.SessionId);
        while (await process.ReadMessageAsync(cancellationToken).ConfigureAwait(false))
        {
            turn.Handle(process.Line.Span);
        }

        if (turn.Problem.Length > 0)
        {
            return new AcpError(0, turn.Problem).End(string.Empty);
        }

        if (!turn.IsDone)
        {
            return RunOutcome.Failure(await process.DescribeExitAsync().ConfigureAwait(false));
        }

        if (request.Permission != PermissionLevel.ReadOnly)
        {
            var merged = await project.MergeAsync(branch, turn.Session, cancellationToken).ConfigureAwait(false);
            sink.Activity(new(CloudRules.Result, merged.Length > 0 ? merged : $"The agent has not pushed the branch {branch}, so nothing changed in the project."));
        }

        return RunOutcome.Success;
    }

    /// <summary>Creates the arguments. The task itself comes through the input, because it can be long.</summary>
    /// <param name="agent">The agent with its environment in the cloud.</param>
    /// <param name="request">The run.</param>
    /// <returns>The arguments.</returns>
    private static List<string> CreateArguments(AgentSpec agent, RunRequest request)
    {
        List<string> arguments = request.SessionId.Length > 0
            ? ["exec", "resume", "--cloud", "--json"]
            : ["exec", "--cloud", "--env", agent.Cloud, "--json"];
        if (request.Model.Length > 0)
        {
            arguments.AddRange(["--model", request.Model]);
        }

        if (request.Effort.Length > 0)
        {
            arguments.AddRange(["--effort", request.Effort]);
        }

        if (request.SessionId.Length > 0)
        {
            arguments.Add(request.SessionId);
        }

        arguments.Add("-");
        return arguments;
    }

    /// <summary>Tells the agent where it works and how its work gets back.</summary>
    /// <param name="request">The run.</param>
    /// <param name="project">The project.</param>
    /// <param name="branch">The branch for its work.</param>
    /// <returns>The text.</returns>
    private static string WriteNote(RunRequest request, CloudProject project, string branch)
    {
        var place = project.Branch.Length > 0 ? $"You work in a cloud environment. Start from the branch {project.Branch} at commit {project.Start}. " : "You work in a cloud environment. ";
        return place + (request.Permission == PermissionLevel.ReadOnly
            ? "Only read and answer. Do not change files, and do not push anything."
            : $"When you are done and have changed files, commit all of your changes and push them to origin as the new branch {branch}. "
                + "The user gets your work from there. Do not push to another branch, and do not open a pull request.");
    }
}
