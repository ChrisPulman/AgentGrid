// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Tests.Fakes;

/// <summary>Plays one product in the guide's sample task: adding a health check to a small service.</summary>
/// <param name="kind">The product.</param>
/// <param name="release">Lets the documentation finish, so that a picture shows work in progress.</param>
internal sealed class GuideDriver(AgentKind kind, Task release) : IAgentDriver
{
    /// <summary>The prompt of the sample task.</summary>
    internal const string Prompt = "Add a health check to the service, with tests and a short description in the README.";

    /// <summary>The service with its new endpoint.</summary>
    internal const string Service = """
        from fastapi import FastAPI

        from version import BUILD

        app = FastAPI()


        @app.get("/forecast")
        def forecast(city: str):
            return load_forecast(city)


        @app.get("/health")
        def health():
            return {"status": "ok", "build": BUILD}

        """;

    /// <summary>The file of the service.</summary>
    internal const string ServiceFile = "app.py";

    /// <summary>The start of the first sub-task's prompt.</summary>
    private const string ApiMark = "Add GET /health";

    /// <summary>The start of the second sub-task's prompt.</summary>
    private const string TestMark = "Write tests";

    /// <summary>The start of the last sub-task's prompt.</summary>
    private const string DocsMark = "Describe GET /health";

    /// <summary>How the leader shares the work.</summary>
    private const string Plan = $$"""
        The service has one endpoint in app.py and no tests yet. I will share this:

        1. the endpoint
        2. its tests
        3. the description, once the endpoint is there

        ```agentgrid
        {
          "tasks": [
            { "id": "api", "title": "Write the endpoint", "prompt": "{{ApiMark}} to {{ServiceFile}} and return the build number." },
            { "id": "tests", "title": "Add tests", "prompt": "{{TestMark}} for GET /health in test_health.py and run them." },
            { "id": "docs", "title": "Describe it", "after": ["api"], "prompt": "{{DocsMark}} in README.md." }
          ]
        }
        ```
        """;

    /// <summary>What the leader says at the end.</summary>
    private const string Result = """
        GET /health is in place, tested and described.

        ## Changes
        - app.py: the new endpoint returns the status and the build number
        - test_health.py: one test, which passes
        - README.md: how to call it

        ```http
        GET /health
        {"status": "ok", "build": "1.4.2"}
        ```

        Nothing is committed yet. Look at the changes in the Project tab.
        """;

    /// <summary>The used percent of Claude's limit for some hours.</summary>
    private const int ClaudeSession = 20;

    /// <summary>The used percent of Claude's limit for a week.</summary>
    private const int ClaudeWeek = 65;

    /// <summary>The used percent of the limit of Codex.</summary>
    private const int CodexWeek = 30;

    /// <summary>The used percent of the limit of Copilot.</summary>
    private const int CopilotMonth = 82;

    /// <inheritdoc/>
    public AgentKind Kind => kind;

    /// <inheritdoc/>
    public string CommandName => "agentgrid-agent-that-is-not-installed";

    /// <inheritdoc/>
    public Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        var soon = TimeProvider.System.GetUtcNow().AddHours(1).ToUnixTimeSeconds();
        var later = TimeProvider.System.GetUtcNow().AddDays(1).ToUnixTimeSeconds();
        string[] efforts = ["low", "medium", "high", "xhigh", "max"];
        ModelInfo[] models =
        [
            CreateModel("Opus 5.6", "For complex work and everyday tasks", efforts),
            CreateModel("Fable 5.2", "For your toughest challenges", efforts),
            CreateModel("Sonnet 5.6", "Most efficient for simpler tasks", efforts),
        ];
        models = kind == AgentKind.Claude ? models : [new("default", "Default", string.Empty, IsDefault: true, efforts)];
        return Task.FromResult(new AgentInstallation(agent.Id, kind, agent.Name, "2.1", string.Empty, models, default)
        {
            Skills = [new("code-review", "Reviews a change"), new("release-notes", "Writes release notes")],
            Servers = ["github"],
            Usage = kind switch
            {
                AgentKind.Claude => [new("5 hours", ClaudeSession, soon, IsForAll: true), new("Weekly · all models", ClaudeWeek, later, IsForAll: true)],
                AgentKind.Codex => [new("Weekly", CodexWeek, later, IsForAll: true)],
                _ => [new("Monthly · credits", CopilotMonth, later, IsForAll: true)],
            },
        });
    }

    /// <inheritdoc/>
    public async Task<RunOutcome> RunAsync(AgentSpec agent, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
    {
        sink.Started();
        sink.Session("guide");
        var answer = await WorkAsync(request, sink, cancellationToken).ConfigureAwait(false);
        sink.Text(OutputChannel.Answer, Encoding.UTF8.GetBytes(answer));
        return RunOutcome.Success;
    }

    /// <summary>Creates a model. The first one is what Claude Code uses by itself.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="description">What it is for.</param>
    /// <param name="efforts">Its efforts.</param>
    /// <returns>The model.</returns>
    private static ModelInfo CreateModel(string name, string description, string[] efforts) =>
        new(name, name, description, name.StartsWith("Opus", StringComparison.Ordinal), efforts) { DefaultEffort = "medium", HasUltracode = true };

    /// <summary>Writes a file in the agent's copy of the project.</summary>
    /// <param name="request">The request.</param>
    /// <param name="sink">Receives the activity.</param>
    /// <param name="name">The file.</param>
    /// <param name="content">Its content.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Write(RunRequest request, IRunSink sink, string name, string content)
    {
        sink.Activity(new("Edit", name));
        File.WriteAllText(Path.Combine(request.WorkingDirectory, name), content);
    }

    /// <summary>Does one part of the sample.</summary>
    /// <param name="request">The request.</param>
    /// <param name="sink">Receives the progress.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The answer.</returns>
    private async Task<string> WorkAsync(RunRequest request, IRunSink sink, CancellationToken cancellationToken)
    {
        if (request.Prompt.StartsWith(ApiMark, StringComparison.Ordinal))
        {
            sink.Activity(new("Read", ServiceFile));
            Write(request, sink, ServiceFile, Service);
            return "GET /health returns the status and the build number.";
        }

        if (request.Prompt.StartsWith(TestMark, StringComparison.Ordinal))
        {
            Write(request, sink, "test_health.py", "from app import health\n\n\ndef test_status():\n    assert health()[\"status\"] == \"ok\"\n");
            var isAllowed = await sink.ApproveAsync(new("Run a command", "python -m pytest test_health.py"), cancellationToken).ConfigureAwait(false);
            return isAllowed ? "The test passes." : "The tests are written, but I did not run them.";
        }

        if (request.Prompt.StartsWith(DocsMark, StringComparison.Ordinal))
        {
            sink.Activity(new("Read", "README.md"));
            await release.WaitAsync(cancellationToken).ConfigureAwait(false);
            Write(request, sink, "README.md", "# Weather service\n\nCall `GET /health` to see whether it runs.\n");
            return "The README describes the call.";
        }

        return request.Prompt.Contains("# Result of", StringComparison.Ordinal) ? Result : Plan;
    }
}
