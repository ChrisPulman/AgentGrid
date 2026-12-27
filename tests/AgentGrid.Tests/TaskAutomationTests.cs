// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises the task automation contract without a live installation.</summary>
internal sealed class TaskAutomationTests
{
    /// <summary>The example prompt.</summary>
    private const string Greeting = "hello";

    /// <summary>The status operation.</summary>
    private const string StatusAction = "status";

    /// <summary>The answer property and sample text.</summary>
    private const string AnswerText = "answer";

    /// <summary>The phase property.</summary>
    private const string PhaseProperty = "phase";

    /// <summary>The example installation.</summary>
    private const string Installation = "agent";

    /// <summary>The test timeout.</summary>
    private const int DeadlineSeconds = 20;

    /// <summary>The host capacity.</summary>
    private const int HostCapacity = 2;

    /// <summary>The test question identifier.</summary>
    private const int ApprovalId = 7;

    /// <summary>Real TLS submission is idempotent and status replays the final answer.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AuthenticatedSubmissionAndReplay()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        var id = Guid.NewGuid();
        var options = new TaskOptions(TaskOptions.Submit, id, master.Catalog[0].Id, node.Folder, PermissionLevel.ReadOnly);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(DeadlineSeconds));
        await using var output = new StringWriter();
        await Assert.That(await TaskCatalog.RunAsync(node.Endpoint, output, timeout.Token)).IsEqualTo(0);
        using var catalog = JsonDocument.Parse(output.ToString());
        await Assert.That(catalog.RootElement[0].GetProperty("installationId").GetString()).IsEqualTo(master.Catalog[0].Id);
        _ = output.GetStringBuilder().Clear();
        await Assert.That(await TaskAutomation.RunAsync(node.Endpoint, options, Greeting, output, timeout.Token)).IsEqualTo(0);
        _ = master.Link.AttachRun(id, 0);
        await master.ReachAsync(id, RunPhase.Completed);
        _ = output.GetStringBuilder().Clear();
        await Assert.That(await TaskAutomation.RunAsync(node.Endpoint, options, Greeting, output, timeout.Token)).IsEqualTo(0);
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(1);
        _ = output.GetStringBuilder().Clear();
        await Assert.That(await TaskAutomation.RunAsync(node.Endpoint, options with { Action = StatusAction }, string.Empty, output, timeout.Token)).IsEqualTo(0);
        using var json = JsonDocument.Parse(output.ToString());
        await Assert.That(json.RootElement.GetProperty(AnswerText).GetString()).IsEqualTo(Greeting);
        await Assert.That(json.RootElement.GetProperty(PhaseProperty).GetString()).IsEqualTo("Completed");
        await Assert.That(node.Driver.Requests.ToArray()[0].Permission).IsEqualTo(PermissionLevel.ReadOnly);
        _ = output.GetStringBuilder().Clear();
        await Assert.That(await TaskAutomation.RunAsync(node.Endpoint, options with { Action = "events" }, string.Empty, output, timeout.Token)).IsEqualTo(0);
        await Assert.That(output.ToString().Contains(AnswerText, StringComparison.Ordinal)).IsTrue();
    }

    /// <summary>Unknown tasks and host refusals return explicit failures.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnknownAndRefusedTasks()
    {
        await using var node = new TestNode();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(DeadlineSeconds));
        await using var output = new StringWriter();
        var options = new TaskOptions(StatusAction, Guid.NewGuid(), "missing", node.Folder, PermissionLevel.ReadOnly);
        await Assert.That(await TaskAutomation.RunAsync(node.Endpoint, options, string.Empty, output, timeout.Token)).IsEqualTo(TaskExit.Unknown);
        _ = output.GetStringBuilder().Clear();
        await Assert.That(await TaskAutomation.RunAsync(node.Endpoint, options with { Action = TaskOptions.Submit, Permission = PermissionLevel.Full }, Greeting, output, timeout.Token)).IsEqualTo(1);
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(0);
    }

    /// <summary>Streaming stops at a question while cancellation remains available.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task QuestionsAndCancellationOverTls()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(DeadlineSeconds));
        await using var output = new StringWriter();
        var options = new TaskOptions(TaskOptions.Submit, Guid.NewGuid(), master.Catalog[0].Id, node.Folder, PermissionLevel.Supervised);
        _ = await TaskAutomation.RunAsync(node.Endpoint, options, FakeDriver.AskPrompt, output, timeout.Token);
        _ = master.Link.AttachRun(options.Id, 0);
        await master.ReachAsync(options.Id, RunPhase.AwaitingApproval);
        _ = output.GetStringBuilder().Clear();
        await Assert.That(await TaskAutomation.RunAsync(node.Endpoint, options with { Action = "events" }, string.Empty, output, timeout.Token)).IsEqualTo(TaskExit.Question);
        await Assert.That(output.ToString().Contains("question", StringComparison.Ordinal)).IsTrue();
        _ = output.GetStringBuilder().Clear();
        _ = await TaskAutomation.RunAsync(node.Endpoint, options with { Action = "cancel" }, string.Empty, output, timeout.Token);
        await master.ReachAsync(options.Id, RunPhase.Cancelled);
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(1);
    }

    /// <summary>Automation obeys the host capacity rather than claiming interactive priority.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HostCapacityQueuesAdditionalTasks()
    {
        await using var node = new TestNode();
        node.Driver.IsStuck = true;
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(DeadlineSeconds));
        await using var output = new StringWriter();
        var options = new TaskOptions(TaskOptions.Submit, Guid.NewGuid(), master.Catalog[0].Id, node.Folder, PermissionLevel.ReadOnly);
        _ = await TaskAutomation.RunAsync(node.Endpoint, options, "one", output, timeout.Token);
        _ = await TaskAutomation.RunAsync(node.Endpoint, options with { Id = Guid.NewGuid() }, "two", output, timeout.Token);
        var third = options with { Id = Guid.NewGuid() };
        _ = await TaskAutomation.RunAsync(node.Endpoint, third, "three", output, timeout.Token);
        _ = output.GetStringBuilder().Clear();
        await Assert.That(await TaskAutomation.RunAsync(node.Endpoint, third with { Action = StatusAction }, string.Empty, output, timeout.Token)).IsEqualTo(0);
        using var json = JsonDocument.Parse(output.ToString());
        await Assert.That(json.RootElement.GetProperty(PhaseProperty).GetString()).IsEqualTo("Queued");
        await Assert.That(node.Driver.Requests.Count).IsLessThanOrEqualTo(HostCapacity);
    }

    /// <summary>Automation refuses an unpaired credential before submitting work.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InvalidCredentialsCannotSubmit()
    {
        await using var node = new TestNode();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(DeadlineSeconds));
        await using var output = new StringWriter();
        var options = new TaskOptions(TaskOptions.Submit, Guid.NewGuid(), Installation, node.Folder, PermissionLevel.ReadOnly);
        await Assert.That(async () => await TaskAutomation.RunAsync(
            node.Endpoint with { Token = "unpaired" },
            options,
            Greeting,
            output,
            timeout.Token)).Throws<System.Security.Authentication.AuthenticationException>();
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(0);
    }

    /// <summary>Submission requires explicit target and defaults to restricted access.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SubmissionDefaultsToReadOnly()
    {
        var id = Guid.NewGuid();
        var options = TaskOptions.Parse([TaskOptions.Submit, "--id", id.ToString(), "--installation", Installation, "--directory", "/work"]);
        await Assert.That(options.Id).IsEqualTo(id);
        await Assert.That(options.Permission).IsEqualTo(PermissionLevel.ReadOnly);
        await Assert.That(options.Installation).IsEqualTo(Installation);
    }

    /// <summary>Unrestricted automation is rejected before accessing credentials.</summary>
    /// <param name="permission">The forbidden level.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("Full")]
    [Arguments("AutoEdit")]
    [Arguments("3")]
    internal async Task ElevatedPermissionsAreRejected(string permission) =>
        await Assert.That(() => TaskOptions.Parse(
            [TaskOptions.Submit, "--id", Guid.NewGuid().ToString(), "--installation", Installation, "--directory", "/work", "--permission", permission])).Throws<ArgumentException>();

    /// <summary>Invalid identifiers cannot accidentally create a second task.</summary>
    /// <param name="id">The invalid identifier.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("invalid")]
    [Arguments("00000000-0000-0000-0000-000000000000")]
    internal async Task InvalidIdentifiersAreRejected(string id) =>
        await Assert.That(() => TaskOptions.Parse([StatusAction, "--id", id])).Throws<ArgumentException>();

    /// <summary>Malformed or ambiguous options are rejected.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DuplicateAndUnknownOptionsAreRejected()
    {
        var id = Guid.NewGuid().ToString();
        await Assert.That(() => TaskOptions.Parse([StatusAction, "--id", id, "--id", id])).Throws<ArgumentException>();
        await Assert.That(() => TaskOptions.Parse([TaskOptions.Submit, "--id", id])).Throws<ArgumentException>();
        await Assert.That(() => TaskOptions.Parse([StatusAction, "--id", id, "--approve", "true"])).Throws<ArgumentException>();
        await Assert.That(static () => TaskOptions.Parse([StatusAction, "--id"])).Throws<ArgumentException>();
    }

    /// <summary>Answer replay is ordered and repeated events are ignored.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReplayBuildsStructuredAnswer()
    {
        var id = Guid.NewGuid();
        var observation = new TaskObservation(id, null);
        await Assert.That(observation.Accept(Guid.NewGuid(), 1)).IsFalse();
        await Assert.That(observation.Accept(id, 1)).IsTrue();
        observation.OnText(new(id, 0), OutputChannel.Answer, "answer"u8);
        await Assert.That(observation.Accept(id, 1)).IsFalse();
        observation.OnText(new(id, 0), OutputChannel.Reasoning, "private"u8);
        observation.OnPhase(new(id, 0), new(RunPhase.Completed));
        var json = JsonSerializer.Serialize(observation.Snapshot(), TaskJsonContext.Default.TaskReply);
        using var document = JsonDocument.Parse(json);
        await Assert.That(document.RootElement.GetProperty(AnswerText).GetString()).IsEqualTo(AnswerText);
        await Assert.That(document.RootElement.GetProperty(PhaseProperty).GetString()).IsEqualTo("Completed");
        await Assert.That(observation.ExitCode).IsEqualTo(0);
    }

    /// <summary>Questions remain pending until an external trusted master answers.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PendingQuestionsAreExposedWithoutApproval()
    {
        var id = Guid.NewGuid();
        await using var events = new StringWriter();
        var observation = new TaskObservation(id, events);
        observation.OnApproval(new(id, 0), ApprovalId, new(new("edit", "file"), []));
        await Assert.That(observation.ExitCode).IsEqualTo(TaskExit.Question);
        await Assert.That(observation.Snapshot().Questions.Length).IsEqualTo(1);
        await Assert.That(events.ToString().Contains("question", StringComparison.Ordinal)).IsTrue();
        observation.OnApprovalResolved(new(id, 0), ApprovalId, RunAnswer.Declined);
        await Assert.That(observation.Questions.Count).IsEqualTo(0);
    }

    /// <summary>Failure and cancellation produce unsuccessful task results.</summary>
    /// <param name="phase">The failed terminal phase.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(RunPhase.Failed)]
    [Arguments(RunPhase.Cancelled)]
    internal async Task TerminalFailuresAreNonzero(RunPhase phase)
    {
        var id = Guid.NewGuid();
        var observation = new TaskObservation(id, null);
        observation.OnPhase(new(id, 0), new(phase));
        await Assert.That(observation.IsFinished).IsTrue();
        await Assert.That(observation.ExitCode).IsEqualTo(1);
    }

    /// <summary>Known running tasks can be polled without terminal failure.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InitialListDistinguishesUnknownTasks()
    {
        var id = Guid.NewGuid();
        var observation = new TaskObservation(id, null);
        observation.OnRuns([new(id, false, Guid.NewGuid(), 0, RunPhase.Running, "task")]);
        await Assert.That(observation.Found).IsTrue();
        await Assert.That(observation.ExitCode).IsEqualTo(0);
        await Assert.That(observation.Snapshot().Phase).IsEqualTo("Running");
        observation.OnRuns([]);
        await Assert.That(observation.Found).IsFalse();
    }

    /// <summary>Usage failures are still JSON for script callers.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InvalidCommandReturnsJson()
    {
        await using var output = new StringWriter();
        var code = await TaskCommand.RunAsync(["unknown"], TextReader.Null, output);
        using var json = JsonDocument.Parse(output.ToString());
        await Assert.That(code).IsEqualTo(TaskExit.Usage);
        await Assert.That(json.RootElement.GetProperty("type").GetString()).IsEqualTo("usage");
    }
}
