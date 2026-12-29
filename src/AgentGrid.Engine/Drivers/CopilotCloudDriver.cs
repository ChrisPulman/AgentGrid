// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Updates;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.Runs;

namespace AgentGrid.Engine.Drivers;

/// <summary>
/// Gives tasks to the cloud agent of GitHub Copilot through the command line of GitHub. The agent opens a pull request, and its commits get into the project.
/// It takes no further messages, so a conversation goes on with a new task that starts from the branch of the last one.
/// </summary>
/// <param name="run">Runs the command line with its folder, arguments and input, or <see langword="null"/> for the real one.</param>
/// <param name="pause">The time between two looks at a task, or <see langword="null"/> for the usual one.</param>
internal sealed class CopilotCloudDriver(Func<AgentSpec, string, string[], string, CancellationToken, Task<GitResult>>? run = null, TimeSpan? pause = null) : IAgentDriver
{
    /// <summary>The program that gives the tasks.</summary>
    internal const string Program = "gh";

    /// <summary>The first version of the program that can.</summary>
    private const string FirstVersion = "2.80.0";

    /// <summary>The command for tasks.</summary>
    private const string TaskCommand = "agent-task";

    /// <summary>The option that chooses what to show.</summary>
    private const string Fields = "--json";

    /// <summary>How often in a row a look may fail, for example without a network.</summary>
    private const int MaxFailures = 20;

    /// <summary>The time between two looks at a task.</summary>
    private static readonly TimeSpan _usualPause = TimeSpan.FromSeconds(20);

    /// <summary>Runs the command line.</summary>
    private readonly Func<AgentSpec, string, string[], string, CancellationToken, Task<GitResult>> _run = run ?? RunProgramAsync;

    /// <inheritdoc/>
    public AgentKind Kind => AgentKind.Copilot;

    /// <inheritdoc/>
    public string CommandName => string.Empty;

    /// <inheritdoc/>
    public bool IsCloud => true;

    /// <inheritdoc/>
    public async Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        var folder = Path.GetTempPath();
        var version = AgentVersion.Parse((await _run(agent, folder, ["--version"], string.Empty, cancellationToken).ConfigureAwait(false)).Output);
        var problem = string.Empty;
        if (ReleaseVersion.IsNewer(FirstVersion, version))
        {
            problem = $"The cloud agent needs version {FirstVersion} or newer of the GitHub command line. Get it from https://cli.github.com";
        }
        else if (!(await _run(agent, folder, ["auth", "status"], string.Empty, cancellationToken).ConfigureAwait(false)).IsSuccess)
        {
            problem = "The GitHub command line is not signed in on this node. Open a terminal there and run: gh auth login";
        }

        return new(agent.Id, Kind, agent.Name, version, problem, [], default);
    }

    /// <inheritdoc/>
    public async Task<RunOutcome> RunAsync(AgentSpec agent, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
    {
        if (Check(request) is { Length: > 0 } problem)
        {
            return RunOutcome.Failure(problem);
        }

        var project = await CloudProject.OpenAsync(request, cancellationToken).ConfigureAwait(false);
        if (project.Repository.Length == 0)
        {
            return RunOutcome.Failure("The cloud agent of Copilot only works on projects from GitHub.");
        }

        // The conversation has the name of the branch of the last pull request.
        var start = project.Branch.Length > 0 ? project.Branch : request.SessionId;
        string[] arguments = [TaskCommand, "create", "--repo", project.Repository, "--base", start, "--from-file", "-"];
        var note = request.SharedMemory ? "For a memory operation, put only the requested JSON in the pull request body. Do not include secrets or private material." : string.Empty;
        var created = await _run(agent, project.Root, arguments, CloudRules.Write(request, note), cancellationToken).ConfigureAwait(false);
        if (!created.IsSuccess)
        {
            return new AcpError(0, $"{created.Problem} {created.Output}".Trim()).End(string.Empty);
        }

        var task = FindTask(created.Output);
        if (task.Length == 0)
        {
            return RunOutcome.Failure($"GitHub has the task, but does not say where it is. Look at https://github.com/copilot/agents. {created.Output.Trim()}");
        }

        sink.Started();
        sink.Activity(new("Task in the cloud", created.Output.Trim()));
        var (state, address) = await FollowAsync(agent, project.Root, task, sink, cancellationToken).ConfigureAwait(false);
        if (!MatchesSession(created.Output, address, task, state))
        {
            return RunOutcome.Failure("GitHub did not confirm the expected Copilot task identity.");
        }

        return state != "completed"
            ? RunOutcome.Failure($"The task ended in the cloud with the state {state.Replace('_', ' ')}. {created.Output.Trim()}")
            : await CollectAsync(agent, project, address, sink, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Finds the identifier of a task in the address that the program shows.</summary>
    /// <param name="output">What the program shows.</param>
    /// <returns>The identifier, or an empty string.</returns>
    internal static string FindTask(string output)
    {
        var found = string.Empty;
        foreach (var part in output.Split(['/', ' ', '\n', '\r', '?', '#'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Guid.TryParseExact(part, "D", out var id))
            {
                continue;
            }

            if (id == Guid.Empty || (found.Length > 0 && !string.Equals(found, part, StringComparison.OrdinalIgnoreCase)))
            {
                return string.Empty;
            }

            found = part;
        }

        return found;
    }

    /// <summary>Checks the final pull request against the session link when GitHub provided one.</summary>
    /// <param name="output">Creation output from the GitHub CLI.</param>
    /// <param name="address">Reported pull request.</param>
    /// <param name="task">Expected job identity.</param>
    /// <param name="state">Reported session status.</param>
    /// <returns>Whether the session link agrees with the final poll.</returns>
    private static bool MatchesSession(string output, string address, string task, string state)
    {
        if (state != "completed")
        {
            return state != "unverified";
        }

        const string Route = "/agent-sessions/";
        var start = output.IndexOf(Route, StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return true;
        }

        var link = output.AsSpan(0, start).TrimEnd();
        var separator = link.LastIndexOfAny(' ', '\n', '\t');
        return link[(separator + 1)..].Equals(address, StringComparison.OrdinalIgnoreCase)
            && output.AsSpan(start + Route.Length).StartsWith(task, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Checks whether the agent can keep to what a run asks for.</summary>
    /// <param name="request">The run.</param>
    /// <returns>Why it cannot, or an empty string.</returns>
    private static string Check(RunRequest request) => request.Permission == PermissionLevel.ReadOnly
        ? "The cloud agent of Copilot always opens a pull request, so it cannot only read. Give this node the access AutoEdit in Settings, Nodes."
        : CloudRules.Check(request);

    /// <summary>Runs the program.</summary>
    /// <param name="agent">The agent with the path of the program.</param>
    /// <param name="folder">The folder.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="input">What the program reads.</param>
    /// <param name="cancellationToken">Stops the program.</param>
    /// <returns>How it ended.</returns>
    /// <exception cref="InvalidOperationException">The program does not start.</exception>
    private static async Task<GitResult> RunProgramAsync(AgentSpec agent, string folder, string[] arguments, string input, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(agent.Path, arguments)
        {
            WorkingDirectory = folder,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        start.Environment["GH_PROMPT_DISABLED"] = "1";
        start.Environment["NO_COLOR"] = "1";
        foreach (var (name, value) in agent.Environment)
        {
            start.Environment[name] = value;
        }

        try
        {
            return await ToolProcess.RunAsync(start, cancellationToken, input).ConfigureAwait(false);
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException($"{agent.Name} could not be started: {exception.Message}", exception);
        }
    }

    /// <summary>Reads the state of a task.</summary>
    /// <param name="output">The state as the program writes it.</param>
    /// <param name="task">The session created by this invocation.</param>
    /// <returns>The state and the address of the pull request.</returns>
    private static (string State, string Address) ReadState(string output, string task)
    {
        var content = new JsonCursor(Encoding.UTF8.GetBytes(output));
        return string.Equals(task, content["id"u8].GetString(), StringComparison.OrdinalIgnoreCase)
            ? (content["state"u8].GetString(), content["pullRequestUrl"u8].GetString())
            : ("unverified", string.Empty);
    }

    /// <summary>Reads a pull request.</summary>
    /// <param name="output">The request as the program writes it.</param>
    /// <param name="address">Its address.</param>
    /// <param name="sink">The current provider turn.</param>
    /// <returns>Its text and its branch.</returns>
    private static (string Text, string Branch) ReadRequest(string output, string address, IRunSink sink)
    {
        var content = new JsonCursor(Encoding.UTF8.GetBytes(output));
        var body = content["body"u8].GetString();
        var text = sink is SharedMemoryTurn.MemorySink memory && memory.IsMemoryReply(body)
            ? body
            : $"**{content["title"u8].GetString()}**\n\n{body}\n\n{address}";
        return (text, content["headRefName"u8].GetString());
    }

    /// <summary>Waits for the end of a task.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="folder">The folder.</param>
    /// <param name="task">The task.</param>
    /// <param name="sink">Hears that the agent works.</param>
    /// <param name="cancellationToken">Stops the wait, but not the task.</param>
    /// <returns>The last state and the address of the pull request.</returns>
    private async Task<(string State, string Address)> FollowAsync(AgentSpec agent, string folder, string task, IRunSink sink, CancellationToken cancellationToken)
    {
        var failures = 0;
        while (true)
        {
            var result = await _run(agent, folder, [TaskCommand, "view", task, Fields, "id,state,pullRequestUrl"], string.Empty, cancellationToken).ConfigureAwait(false);
            failures = result.IsSuccess ? 0 : failures + 1;
            if (failures > MaxFailures)
            {
                _ = result.Require();
            }

            var (state, address) = result.IsSuccess ? ReadState(result.Output, task) : (string.Empty, string.Empty);
            if (state is not ("" or "queued" or "in_progress"))
            {
                return (state, address);
            }

            sink.Working();
            await Task.Delay(pause ?? _usualPause, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Shows what the agent wrote about its work and merges it.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="project">The project.</param>
    /// <param name="address">The pull request, or an empty string when the agent has opened none.</param>
    /// <param name="sink">Receives the text.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>How the run ended.</returns>
    private async Task<RunOutcome> CollectAsync(AgentSpec agent, CloudProject project, string address, IRunSink sink, CancellationToken cancellationToken)
    {
        if (address.Length == 0)
        {
            return RunOutcome.Failure("The agent ended in the cloud without a pull request.");
        }

        var prefix = $"https://github.com/{project.Repository}/pull/";
        if (!address.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || !int.TryParse(address.AsSpan(prefix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number)
            || number <= 0)
        {
            return RunOutcome.Failure("GitHub returned a pull request outside the expected repository.");
        }

        var output = (await _run(agent, project.Root, ["pr", "view", address, Fields, "title,body,headRefName"], string.Empty, cancellationToken).ConfigureAwait(false)).Require();
        var (text, branch) = ReadRequest(output, address, sink);
        sink.Text(OutputChannel.Answer, Encoding.UTF8.GetBytes(text));
        sink.Session(branch);
        var merged = await project.MergeAsync(branch, branch, cancellationToken).ConfigureAwait(false);
        sink.Activity(new(CloudRules.Result, merged.Length > 0 ? merged : "The branch of the pull request is gone, so nothing changed in the project."));
        return RunOutcome.Success;
    }
}
