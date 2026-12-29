// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.Runs;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests the agents that work in the cloud of their makers.</summary>
internal sealed class CloudAgentTests
{
    /// <summary>GitHub task creation command.</summary>
    private const string CreateCommand = "create";

    /// <summary>The name of the server in the project.</summary>
    private const string Origin = "origin";

    /// <summary>The tokens that the fake agent has read.</summary>
    private const int Input = 120;

    /// <summary>The tokens that the fake agent has written.</summary>
    private const int Output = 30;

    /// <summary>The conversation of the fake agent.</summary>
    private const string Session = "thread-1";

    /// <summary>The end of a turn of Codex.</summary>
    private const string TurnEnd = """{"type":"turn.completed","usage":{"input_tokens":120,"cached_input_tokens":20,"output_tokens":30}}""";

    /// <summary>The start of a conversation with Codex.</summary>
    private const string TurnStart = $$"""{"type":"thread.started","thread_id":"{{Session}}"}""";

    /// <summary>The first content of the new file.</summary>
    private const string First = "one\n";

    /// <summary>The second content of the new file.</summary>
    private const string Second = "two\n";

    /// <summary>The branch of the pull request.</summary>
    private const string RequestBranch = "copilot/add-check";

    /// <summary>The identifier of the task on GitHub.</summary>
    private const string TaskId = "e2fa49d2-f164-4a56-ab99-498090b8fcdf";

    /// <summary>Structured contribution sent by both simulated cloud providers.</summary>
    private const string CloudReply = """{\"agentGridMemory\":\"cloud-job\",\"operation\":\"remember\",\"text\":\"The greenhouse panels use amber glass insulation.\"}""";

    /// <summary>Output from the simulated Codex job.</summary>
    private static readonly string[] _jobOutput = [TurnStart, $$$"""{"type":"item.completed","item":{"type":"agent_message","text":"{{{CloudReply}}}"}}""", TurnEnd];

    /// <summary>An agent in an environment of Codex Cloud.</summary>
    private static readonly AgentSpec _codex = new("id", AgentKind.Codex, "Codex cloud", "codex", new Dictionary<string, string>()) { Cloud = "env_1" };

    /// <summary>The cloud agent of GitHub.</summary>
    private static readonly AgentSpec _copilot = new("id", AgentKind.Copilot, "Copilot cloud", "gh", new Dictionary<string, string>()) { Cloud = "github" };

    /// <summary>Neither hosted route may start without explicit consent.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CloudMemoryRequiresConsent()
    {
        using var cloud = await CloudRepository.CreateAsync();
        var request = cloud.CreateRun() with { SharedMemory = true };
        using var run = new RunExecution(request, TimeProvider.System);
        var codex = await SharedMemoryTurn.RunAsync(new CodexCloudDriver(), _codex, request, run);
        var copilot = await SharedMemoryTurn.RunAsync(new CopilotCloudDriver(), _copilot, request, run);
        await Assert.That(codex.Message).Contains("explicit cloud export");
        await Assert.That(copilot.Message).Contains("explicit cloud export");
    }

    /// <summary>Real host storage and both cloud parsers exchange a reviewed fact through simulated jobs.</summary>
    /// <param name="copilot">Selects the pull request transport.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task CloudMemoryRoundTrip(bool copilot)
    {
        const string fact = "The observatory panels use cobalt ceramic insulation.";
        const string update = "The greenhouse panels use amber glass insulation.";
        const string owner = "Master";
        const string search = "recall";
        const string challenge = "cloud-job";
        using var folder = new TestFolder();
        using var cloud = await CloudRepository.CreateAsync();
        await using var memory = new TaskMemory(folder.Path, new(Guid.NewGuid(), Guid.NewGuid(), 0, Guid.Empty), TimeProvider.System);
        _ = await memory.ExecuteAsync("remember", fact, owner, CancellationToken.None);
        var context = await memory.ExecuteAsync(search, "observatory panels", owner, CancellationToken.None);
        var request = cloud.CreateRun() with { SharedMemory = true, AllowCloudMemory = true, MemoryBinding = memory.Binding, Instructions = context };
        var sink = new SharedMemoryTurn.MemorySink(new RecordingSink(isAllowed: true), challenge, true);
        var received = string.Empty;
        async Task<GitResult> InvokeAsync(string[] arguments, string text)
        {
            if (arguments[1] == CreateCommand)
            {
                received = text;
                await cloud.PushAsync(RequestBranch, First);
                return new(0, $"https://github.com/{CloudRepository.Name}/pull/7/agent-sessions/{TaskId}\n", string.Empty);
            }

            var payload = arguments[0] == "pr"
                ? $$"""{"body":"{{CloudReply}}","headRefName":"{{RequestBranch}}"}"""
                : $$"""{"id":"{{TaskId}}","state":"completed","pullRequestUrl":"https://github.com/{{CloudRepository.Name}}/pull/7"}""";
            return new(0, payload, string.Empty);
        }

        var agent = new CloudAgent(text =>
        {
            received = text;
            return Task.FromResult(_jobOutput);
        });
        IAgentDriver driver = copilot
            ? new CopilotCloudDriver((_, _, arguments, text, _) => InvokeAsync(arguments, text), TimeSpan.Zero)
            : new CodexCloudDriver((_, _, arguments) => agent.Start(arguments));
        await Assert.That(await driver.RunAsync(copilot ? _copilot : _codex, request, sink, CancellationToken.None)).IsEqualTo(RunOutcome.Success);
        await Assert.That(received).Contains(fact);
        await Assert.That(SharedMemoryTurn.TryRead(sink.Answer, challenge, true, out var operation, out var value)).IsTrue();
        _ = await memory.Bind(request, CancellationToken.None)(operation, value, CancellationToken.None);
        await Assert.That(await memory.ExecuteAsync(search, "greenhouse panels", owner, CancellationToken.None)).Contains(update);
    }

    /// <summary>Only a complete reply from the current job may request a follow-up.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CloudMemoryBindsToJob()
    {
        const string reply = """{"agentGridMemory":"job-a","operation":"remember","text":"Use cobalt ceramic panels."}""";
        var sink = new RecordingSink(true);
        var active = new SharedMemoryTurn.MemorySink(sink, "job-a", true);
        await Assert.That(active.IsMemoryReply(reply)).IsTrue();
        await Assert.That(active.IsMemoryReply($"Example: {reply}")).IsFalse();
        await Assert.That(new SharedMemoryTurn.MemorySink(sink, "job-b", true).IsMemoryReply(reply)).IsFalse();
        await Assert.That(new SharedMemoryTurn.MemorySink(sink, "job-a").IsMemoryReply(reply)).IsFalse();
    }

    /// <summary>Codex gets the task and the commit, its events are shown, and its branch gets into the project. A second turn only merges what is new.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CodexWorksInItsCloud()
    {
        using var cloud = await CloudRepository.CreateAsync();
        var head = (await cloud.Project.GitAsync("rev-parse", "HEAD")).Trim();
        var request = cloud.CreateRun();
        var content = First;
        var agent = new CloudAgent(async _ =>
        {
            await cloud.PushAsync($"agentgrid/{request.RunId:N}", content);
            return
            [
                TurnStart,
                """{"type":"item.started","item":{"type":"command_execution","command":"dotnet test"}}""",
                """{"type":"item.completed","item":{"type":"reasoning","text":"Thinking"}}""",
                """{"type":"item.completed","item":{"type":"agent_message","text":"Done"}}""",
                TurnEnd,
            ];
        });
        var driver = new CodexCloudDriver((_, _, arguments) => agent.Start(arguments));
        var sink = new RecordingSink(isAllowed: true);
        await Assert.That(await driver.RunAsync(_codex, request, sink, CancellationToken.None)).IsEqualTo(RunOutcome.Success);
        await Assert.That(agent.Arguments).IsEqualTo("exec --cloud --env env_1 --json -");
        await Assert.That(agent.Task).Contains("Be brief").And.Contains("Add a check").And.Contains(head).And.Contains($"agentgrid/{request.RunId:N}");
        await Assert.That(sink.Answer.ToString().Trim()).IsEqualTo("Done");
        await Assert.That(sink.Reasoning.ToString().Trim()).IsEqualTo("Thinking");
        await Assert.That(sink.SessionId).IsEqualTo(Session);
        await Assert.That(sink.Used).IsEqualTo(new(Input, Output));
        await Assert.That(sink.Activities.ConvertAll(static activity => activity.Detail)).Contains("dotnet test");
        await Assert.That(sink.Activities[^1].Detail).Contains(CloudRepository.NewFile);
        await Assert.That(cloud.Project.Read(CloudRepository.NewFile)).IsEqualTo(First);

        // The project has the changes of the first turn now, which are not on its branch. That does not stop the conversation.
        cloud.Project.Write(TestRepository.FileName, "one\ntwo\nthree\nmine\n");
        content = Second;
        request = cloud.CreateRun(Session);
        await Assert.That(await driver.RunAsync(_codex, request, new RecordingSink(isAllowed: true), CancellationToken.None)).IsEqualTo(RunOutcome.Success);
        await Assert.That(agent.Arguments).IsEqualTo($"exec resume --cloud --json {Session} -");
        await Assert.That(cloud.Project.Read(CloudRepository.NewFile)).IsEqualTo(Second);
        await Assert.That(cloud.Project.Read(TestRepository.FileName)).Contains("mine");
    }

    /// <summary>A turn that fails tells why, and a turn that only reads merges nothing.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CodexReportsProblems()
    {
        using var cloud = await CloudRepository.CreateAsync();
        string[] lines = [TurnStart, """{"type":"turn.failed","error":{"message":"The environment is gone"}}"""];
        var agent = new CloudAgent(_ => Task.FromResult(lines));
        var driver = new CodexCloudDriver((_, _, arguments) => agent.Start(arguments));
        var failed = await driver.RunAsync(_codex, cloud.CreateRun(), new RecordingSink(isAllowed: true), CancellationToken.None);
        await Assert.That(failed.Message).Contains("The environment is gone");

        // Codex tried again by itself, and that worked.
        lines = [TurnStart, """{"type":"error","message":"Reconnecting"}""", TurnEnd];
        var sink = new RecordingSink(isAllowed: true);
        await Assert.That(await driver.RunAsync(_codex, cloud.CreateRun(permission: PermissionLevel.ReadOnly), sink, CancellationToken.None)).IsEqualTo(RunOutcome.Success);
        await Assert.That(agent.Task).Contains("Only read");
        await Assert.That(sink.Activities).IsEmpty();

        lines = [TurnStart];
        await Assert.That((await driver.RunAsync(_codex, cloud.CreateRun(), sink, CancellationToken.None)).Message).IsNotEmpty();
        var asking = await driver.RunAsync(_codex, cloud.CreateRun(permission: PermissionLevel.Supervised), sink, CancellationToken.None);
        await Assert.That(asking.Message).Contains("cannot ask");
        var files = await driver.RunAsync(_codex, cloud.CreateRun() with { Files = ["a.png"] }, sink, CancellationToken.None);
        await Assert.That(files.Message).Contains("attached");
    }

    /// <summary>Work that is not on the server never gets there by itself. The run fails and says what to do.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task WorkThatIsNotPushedStaysHere()
    {
        using var cloud = await CloudRepository.CreateAsync();
        cloud.Project.Write(CloudRepository.NewFile, First);
        await Assert.That(() => CloudProject.OpenAsync(cloud.CreateRun(), CancellationToken.None)).Throws<InvalidOperationException>().WithMessageContaining("Commit and push");
        _ = await cloud.Project.CommitAsync("Not pushed", CloudRepository.NewFile);
        await Assert.That(() => CloudProject.OpenAsync(cloud.CreateRun(), CancellationToken.None)).Throws<InvalidOperationException>().WithMessageContaining("Commit and push");
        await Assert.That(await cloud.Project.GitAsync("ls-remote", "--heads", Origin)).DoesNotContain((await cloud.Project.GitAsync("rev-parse", "HEAD")).Trim());
        _ = await cloud.Project.GitAsync("push", "--quiet", Origin, "HEAD:main");
        await Assert.That((await CloudProject.OpenAsync(cloud.CreateRun(), CancellationToken.None)).Branch).IsEqualTo("main");
        _ = await cloud.Project.GitAsync("remote", "remove", Origin);
        await Assert.That(() => CloudProject.OpenAsync(cloud.CreateRun(), CancellationToken.None)).Throws<InvalidOperationException>().WithMessageContaining("GitHub");
    }

    /// <summary>The copy that a host has of a project of another one knows the server, so an agent in the cloud works from it as well.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CopyKnowsTheServer()
    {
        using var cloud = await CloudRepository.CreateAsync();
        using var folder = new TestFolder();
        await using var workspaces = new Workspaces(Path.Combine(folder.Path, "projects"), Path.Combine(folder.Path, "work"), new(Path.Combine(folder.Path, "files"), TimeProvider.System));
        var root = cloud.Project.Root;
        var message = new WorkspaceMessage(Guid.NewGuid(), Guid.NewGuid()) { Folder = root, Remote = await Repository.FindRemoteAsync(root, CancellationToken.None) };
        message = message with { Commit = await Snapshot.TakeAsync(root, $"{message.Id:N}", string.Empty, CancellationToken.None) };
        _ = await workspaces.ImportAsync(message, CancellationToken.None);
        var request = cloud.CreateRun() with { ProjectId = message.ProjectId, Commit = message.Commit, WorkingDirectory = string.Empty };
        request = request with { WorkingDirectory = await workspaces.CheckOutAsync(request, CancellationToken.None) };
        var agent = new CloudAgent(async _ =>
        {
            await cloud.PushAsync($"agentgrid/{request.RunId:N}", First);
            return [TurnStart, TurnEnd];
        });
        var driver = new CodexCloudDriver((_, _, arguments) => agent.Start(arguments));
        await Assert.That(await driver.RunAsync(_codex, request, new RecordingSink(isAllowed: true), CancellationToken.None)).IsEqualTo(RunOutcome.Success);
        var content = await File.ReadAllTextAsync(Path.Combine(request.WorkingDirectory, CloudRepository.NewFile));
        await Assert.That(content.ReplaceLineEndings("\n")).IsEqualTo(First);
    }

    /// <summary>Copilot gets a task through the command line of GitHub, and the commits of its pull request get into the project.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CopilotWorksInItsCloud()
    {
        using var cloud = await CloudRepository.CreateAsync();
        var calls = new List<string>();
        var states = new Queue<string>(["queued", "in_progress", "completed", "completed"]);
        var input = string.Empty;
        async Task<GitResult> RunAsync(string[] arguments, string text)
        {
            calls.Add(string.Join(' ', arguments));
            switch (arguments[1])
            {
                case CreateCommand:
                    {
                        input = text;
                        await cloud.PushAsync(RequestBranch, $"{Guid.NewGuid()}");
                        return new(0, $"https://github.com/{CloudRepository.Name}/pull/7/agent-sessions/{TaskId}\n", string.Empty);
                    }

                case "view" when arguments[0] == "pr":
                    {
                        return new(0, $$"""{"title":"Add a check","body":"It answers.","headRefName":"{{RequestBranch}}"}""", string.Empty);
                    }

                default:
                    {
                        return new(0, $$"""{"id":"{{TaskId}}","state":"{{states.Dequeue()}}","pullRequestUrl":"https://github.com/{{CloudRepository.Name}}/pull/7"}""", string.Empty);
                    }
            }
        }

        var driver = new CopilotCloudDriver((_, _, arguments, text, _) => RunAsync(arguments, text), TimeSpan.Zero);
        var sink = new RecordingSink(isAllowed: true);
        await Assert.That(await driver.RunAsync(_copilot, cloud.CreateRun(), sink, CancellationToken.None)).IsEqualTo(RunOutcome.Success);
        await Assert.That(calls[0]).IsEqualTo($"agent-task create --repo {CloudRepository.Name} --base main --from-file -");
        await Assert.That(calls[1]).Contains(TaskId);
        await Assert.That(input).Contains("Add a check");
        await Assert.That(sink.Answer.ToString()).Contains("It answers.").And.Contains("/pull/7");
        await Assert.That(sink.SessionId).IsEqualTo(RequestBranch);
        var content = cloud.Project.Read(CloudRepository.NewFile);

        calls.Clear();
        await Assert.That(await driver.RunAsync(_copilot, cloud.CreateRun(RequestBranch), sink, CancellationToken.None)).IsEqualTo(RunOutcome.Success);
        await Assert.That(calls[0]).Contains($"--base {RequestBranch}");
        await Assert.That(cloud.Project.Read(CloudRepository.NewFile)).IsNotEqualTo(content);
    }

    /// <summary>Unverified jobs must never reach the pull request or the memory reply parser.</summary>
    /// <param name="identity">The session returned by the poll.</param>
    /// <param name="repository">The repository named in its result.</param>
    /// <param name="state">Reported state.</param>
    /// <param name="problem">Required failure reason.</param>
    /// <returns>The rejected job checks.</returns>
    [Test]
    [Arguments("11111111-2222-3333-4444-555555555555", CloudRepository.Name, "completed", "identity")]
    [Arguments("", CloudRepository.Name, "completed", "identity")]
    [Arguments(TaskId, "someone/else", "completed", "repository")]
    [Arguments(TaskId, CloudRepository.Name, "unexpected", "unexpected")]
    internal async Task RejectsUnverifiedCopilotJob(string identity, string repository, string state, string problem)
    {
        using var cloud = await CloudRepository.CreateAsync();
        var response = $$"""{"id":"{{identity}}","state":"{{state}}","pullRequestUrl":"https://github.com/{{repository}}/pull/7"}""";
        var calls = new List<string>();
        var driver = new CopilotCloudDriver(
            (_, _, arguments, _, _) =>
            {
                calls.Add(string.Join(' ', arguments));
                var output = arguments[1] == CreateCommand ? TaskId : response;
                return Task.FromResult(new GitResult(0, output, string.Empty));
            },
            TimeSpan.Zero);
        var sink = new SharedMemoryTurn.MemorySink(new RecordingSink(isAllowed: true), "job", true);
        var request = cloud.CreateRun() with { SharedMemory = true, AllowCloudMemory = true };
        var result = await driver.RunAsync(_copilot, request, sink, CancellationToken.None);
        const int expectedCalls = 2;
        await Assert.That(result.Message).Contains(problem);
        await Assert.That(calls.Count).IsEqualTo(expectedCalls);
        await Assert.That(calls[1]).Contains("id,state,pullRequestUrl");
        await Assert.That(sink.Answer).IsEmpty();
        await Assert.That(CopilotCloudDriver.FindTask($"{TaskId} {Guid.NewGuid():D}")).IsEmpty();
    }

    /// <summary>A session cannot switch to a different pull request in the correct repository.</summary>
    /// <returns>The refused redirect.</returns>
    [Test]
    internal async Task RejectsChangedSessionPullRequest()
    {
        using var cloud = await CloudRepository.CreateAsync();
        const string Created = $"https://github.com/{CloudRepository.Name}/pull/8/agent-sessions/{TaskId}";
        const string Status = $$"""{"id":"{{TaskId}}","state":"completed","pullRequestUrl":"https://github.com/{{CloudRepository.Name}}/pull/7"}""";
        var driver = new CopilotCloudDriver(
            static (_, _, arguments, _, _) => Task.FromResult(new GitResult(0, arguments[1] == CreateCommand ? Created : Status, string.Empty)),
            TimeSpan.Zero);
        var sink = new RecordingSink(isAllowed: true);
        var result = await driver.RunAsync(_copilot, cloud.CreateRun(), sink, CancellationToken.None);
        await Assert.That(result.Message).Contains("identity");
        await Assert.That(sink.Answer.Length).IsEqualTo(0);
    }

    /// <summary>What Copilot cannot do in the cloud, or does not do, is said.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CopilotReportsProblems()
    {
        using var cloud = await CloudRepository.CreateAsync();
        var sink = new RecordingSink(isAllowed: true);
        var refusing = new CopilotCloudDriver(static (_, _, _, _, _) => Task.FromResult(new GitResult(1, string.Empty, "Copilot is not enabled")), TimeSpan.Zero);
        await Assert.That((await refusing.RunAsync(_copilot, cloud.CreateRun(), sink, CancellationToken.None)).Message).Contains("not enabled");
        await Assert.That((await refusing.RunAsync(_copilot, cloud.CreateRun(permission: PermissionLevel.ReadOnly), sink, CancellationToken.None)).Message).Contains("only read");

        var failing = new CopilotCloudDriver(
            static (_, _, arguments, _, _) => Task.FromResult(new GitResult(
                0,
                arguments[1] == CreateCommand ? TaskId : $$"""{"id":"{{TaskId}}","state":"timed_out","pullRequestUrl":""}""",
                string.Empty)),
            TimeSpan.Zero);
        await Assert.That((await failing.RunAsync(_copilot, cloud.CreateRun(), sink, CancellationToken.None)).Message).Contains("timed out");

        var old = new CopilotCloudDriver(static (_, _, _, _, _) => Task.FromResult(new GitResult(0, "gh version 2.60.0 (2024-11-05)", string.Empty)));
        await Assert.That((await old.ProbeAsync(_copilot, CancellationToken.None)).Problem).Contains("2.80.0");
        var signedOut = new CopilotCloudDriver(static (_, _, arguments, _, _) => Task.FromResult(new GitResult(arguments[0] == "auth" ? 1 : 0, "gh version 2.91.0 (2026-11-05)", string.Empty)));
        await Assert.That((await signedOut.ProbeAsync(_copilot, CancellationToken.None)).Problem).Contains("gh auth login");
        var ready = new CopilotCloudDriver(static (_, _, _, _, _) => Task.FromResult(new GitResult(0, "gh version 2.91.0 (2026-11-05)", string.Empty)));
        await Assert.That((await ready.ProbeAsync(_copilot, CancellationToken.None)).IsUsable).IsTrue();
    }

    /// <summary>Saving a scoped Codex environment preserves local agents without launching a hosted job.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AddCodexJobProfile()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        var local = new LocalAgent { Kind = AgentKind.Codex, Name = "Local test", Path = Environment.ProcessPath! };
        store.SaveSettings(new() { Agents = [local] });
        var id = $"{Guid.NewGuid():D}~asenvcfg_{Guid.NewGuid():N}";
        var refreshes = 0;
        const string hosted = "Hosted test";
        var form = new CodexCloudSetupViewModel(store, () => refreshes++) { Identifier = id, Name = hosted };
        AgentGrid.App.Services.NodeSetup? policy = null;
        form.Register = setup => policy = setup;
        form.Add();
        var saved = store.LoadSettings();
        await Assert.That(policy!.Permission).IsEqualTo(PermissionLevel.ReadOnly);
        await Assert.That(policy.IsWorker).IsTrue();
        await Assert.That(policy.Rank).IsEqualTo(0);
        await Assert.That(saved.Agents[0].Cloud).IsEmpty();
        await Assert.That(saved.Agents[1].Cloud).IsEqualTo(id);
        await Assert.That(saved.Agents[1].Name).IsEqualTo(hosted);
        await Assert.That(form.Message).Contains(hosted);
        await Assert.That(form.Identifier).IsEmpty();
        form.Identifier = id;
        form.Add();
        await Assert.That(form.Message).Contains("already configured");
        await Assert.That(refreshes).IsEqualTo(1);
        await Assert.That(ArgumentGuard.IsSafe(id)).IsFalse();
    }

    /// <summary>Invalid setup input stays editable and cannot create a local fallback or a second account.</summary>
    /// <param name="value">Invalid user input.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("Sample display name")]
    [Arguments("env_bad --flag")]
    [Arguments("bad~asenvcfg_fake")]
    internal async Task RejectInvalidHostedProfile(string value)
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        var form = new CodexCloudSetupViewModel(store, static () => throw new InvalidOperationException()) { Identifier = value };
        form.Add();
        await Assert.That(store.LoadSettings().Agents).IsEmpty();
        await Assert.That(form.Identifier).IsEqualTo(value);
        await Assert.That(form.Message).IsNotEmpty();
    }

    /// <summary>The owner of a node adds an agent in the cloud by hand, and it never takes the place of the installed one.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CloudAgentIsAddedByHand()
    {
        const string Name = "Codex cloud";
        var program = Environment.ProcessPath!;
        var settings = SettingsEditor.AddAgent(new(), AgentKind.Codex, Name, [$"path={program}", "cloud=env_1"]);
        await Assert.That(settings.Agents[0].Cloud).IsEqualTo("env_1");
        var found = AgentLocator.FindAll(settings, AgentProducts.CreateDrivers());
        await Assert.That(found.Find(static agent => agent.Name == Name)?.Cloud).IsEqualTo("env_1");
        await Assert.That(() => SettingsEditor.AddAgent(new(), AgentKind.Codex, Name, [$"path={program}", "cloud=--yolo"])).Throws<InvalidOperationException>();
        await Assert.That(() => SettingsEditor.AddAgent(new(), AgentKind.Claude, Name, [$"path={program}", "cloud=x"])).Throws<InvalidOperationException>().WithMessageContaining("cloud environment");
    }

    /// <summary>Only a repository on GitHub has a name there.</summary>
    /// <param name="address">The address.</param>
    /// <param name="name">The name.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("https://github.com/example/project.git", CloudRepository.Name)]
    [Arguments("https://github.com/example/project", CloudRepository.Name)]
    [Arguments("git@github.com:example/project.git", CloudRepository.Name)]
    [Arguments("https://notgithub.com/example/project", "")]
    [Arguments("https://example.org/example/project", "")]
    internal async Task NameIsReadFromTheAddress(string address, string name) => await Assert.That(CloudProject.ReadName(address)).IsEqualTo(name);
}
