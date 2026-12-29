// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Teams;
using AgentGrid.Core.Teams;

namespace AgentGrid.Tests;

/// <summary>Exercises the Teams command boundary without a Teams connection.</summary>
internal sealed class TeamsRouterTests
{
    /// <summary>Project selection command.</summary>
    private const string SelectProject = "use Alpha";

    /// <summary>Alternate thread identifier.</summary>
    private const string OtherThread = "thread-2";

    /// <summary>Task command.</summary>
    private const string StartTask = "start investigate";

    /// <summary>Pending permission identity.</summary>
    private const string Question = "question-1";

    /// <summary>Distinct final answer.</summary>
    private const string Answer = "unique-final-answer";

    /// <summary>Selected worker lane.</summary>
    private const int WorkerLane = 7;

    /// <summary>Expected number of calls.</summary>
    private const int TwoCalls = 2;

    /// <summary>Authorized tenant.</summary>
    private readonly Guid _tenant = Guid.NewGuid();

    /// <summary>Authorized user.</summary>
    private readonly Guid _user = Guid.NewGuid();

    /// <summary>Other authorized user.</summary>
    private readonly Guid _otherUser = Guid.NewGuid();

    /// <summary>Granted project.</summary>
    private readonly Guid _project = Guid.NewGuid();

    /// <summary>Delivery route.</summary>
    private readonly Guid _route = Guid.NewGuid();

    /// <summary>New deliveries still work after the replay window fills.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task BusySessionAcceptsNewActivities()
    {
        const int window = 4096;
        var router = new TeamsRouter(new FakeHost(_project), _tenant, [Grant()]);
        for (var index = 0; index < window; index++)
        {
            _ = router.Receive(Delivery("help"));
        }

        var next = Delivery(SelectProject);
        await Assert.That(router.Receive(next)).IsNotNull();
        await Assert.That(router.Receive(next)).IsNull();
    }

    /// <summary>Untrusted tenants, users and ungranted channels cannot invoke the host.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task ReceiveRejectsUntrustedIdentityAndChannel()
    {
        var host = new FakeHost(_project);
        var router = new TeamsRouter(host, _tenant, [Grant(channels: false)]);

        await Assert.That(router.Receive(Delivery(SelectProject, tenant: Guid.NewGuid()))).IsNull();
        await Assert.That(router.Receive(Delivery(SelectProject, user: _otherUser))).IsNull();
        await Assert.That(router.Receive(Delivery(SelectProject, channel: true))).IsNull();
        await Assert.That(host.Started.Count).IsEqualTo(0);
        await Assert.That(host.ProjectReads).IsEqualTo(0);
    }

    /// <summary>Selection and active tasks are isolated by conversation, thread and user.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task SelectionAndTasksAreScopedToConversationThreadAndUser()
    {
        var host = new FakeHost(_project);
        var router = new TeamsRouter(host, _tenant, [Grant(), Grant(_otherUser)]);
        _ = router.Receive(Delivery(SelectProject, channel: true));
        _ = router.Receive(Delivery("start other thread", thread: OtherThread, channel: true));
        _ = router.Receive(Delivery("start other channel", conversation: "channel-2", channel: true));
        _ = router.Receive(Delivery("start other user", user: _otherUser, channel: true));
        await Assert.That(host.Started.Count).IsEqualTo(0);

        _ = router.Receive(Delivery("start first task", channel: true));
        await Assert.That(host.Started.Count).IsEqualTo(1);
        await Assert.That(host.Started[0].Project).IsEqualTo(_project);
        await Assert.That(host.Started[0].Prompt).IsEqualTo("first task");

        _ = router.Receive(Delivery("steer wrong thread", thread: OtherThread, channel: true));
        _ = router.Receive(Delivery("steer wrong channel", conversation: "channel-2", channel: true));
        _ = router.Receive(Delivery("steer wrong user", user: _otherUser, channel: true));
        await Assert.That(host.Steering.Count).IsEqualTo(0);
    }

    /// <summary>Commands use the selected task and preserve the worker lane and message.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task CommandsInspectAndSteerTheSelectedTask()
    {
        var host = new FakeHost(_project);
        var router = new TeamsRouter(host, _tenant, [Grant()]);
        _ = router.Receive(Delivery(SelectProject));
        _ = router.Receive(Delivery(StartTask));
        var task = host.Started[0].Task;
        host.Progress[task] = new("Working", false, string.Empty, [new(WorkerLane, "Researcher")]);

        var status = router.Receive(Delivery("status"));
        var workers = router.Receive(Delivery("workers"));
        _ = router.Receive(Delivery("worker 7 inspect logs"));
        _ = router.Receive(Delivery("steer focus on failures"));

        await Assert.That(status).IsNotNull();
        await Assert.That(workers).IsNotNull();
        await Assert.That(status?.Text.Contains("Working", StringComparison.Ordinal) == true).IsTrue();
        await Assert.That(workers?.Text.Contains("Researcher", StringComparison.Ordinal) == true).IsTrue();
        await Assert.That(host.Inspected.Contains(task)).IsTrue();
        await Assert.That(host.Steering.Count).IsEqualTo(TwoCalls);
        await Assert.That(host.Steering[0]).IsEqualTo((task, WorkerLane, "inspect logs"));
        await Assert.That(host.Steering[1]).IsEqualTo((task, 0, "focus on failures"));
    }

    /// <summary>Separate start, steering and memory permissions are enforced.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task CommandsRespectStartSteerAndMemoryGrants()
    {
        var host = new FakeHost(_project);
        var denied = new TeamsRouter(host, _tenant, [new(_user, _project, false, false, false, false, false, false)]);
        _ = denied.Receive(Delivery(SelectProject));
        _ = denied.Receive(Delivery("start forbidden"));
        await Assert.That(host.Started.Count).IsEqualTo(0);

        var limited = new TeamsRouter(host, _tenant, [new(_user, _project, true, false, false, false, false, false)]);
        _ = limited.Receive(Delivery(SelectProject));
        _ = limited.Receive(Delivery("start allowed"));
        await Assert.That(host.Started.Count).IsEqualTo(1);
        await Assert.That(host.Started[0].Memory).IsFalse();
        _ = limited.Receive(Delivery("steer forbidden"));
        _ = limited.Receive(Delivery("worker 1 forbidden"));
        await Assert.That(host.Steering.Count).IsEqualTo(0);
    }

    /// <summary>A permission ticket belongs to its requesting actor and is consumed once.</summary>
    /// <param name="command">The decision command.</param>
    /// <param name="allow">The expected decision.</param>
    /// <returns>The test operation.</returns>
    [Test]
    [Arguments("approve", true)]
    [Arguments("deny", false)]
    internal async Task ApprovalTicketsAreActorBoundAndSingleUse(string command, bool allow)
    {
        var host = new FakeHost(_project);
        var router = new TeamsRouter(host, _tenant, [Grant(), Grant(_otherUser)]);
        _ = router.Receive(Delivery(SelectProject));
        _ = router.Receive(Delivery(StartTask));
        var task = host.Started[0].Task;
        host.Progress[task] = new("Waiting", false, string.Empty, [], Question, "Run a command");
        var approval = Array.Find(router.Updates(), static update => !string.IsNullOrEmpty(update.Reply.Approval))?.Reply.Approval;
        await Assert.That(approval).IsNotNull();

        _ = router.Receive(Delivery($"{command} {approval}", user: _otherUser));
        _ = router.Receive(Delivery($"{command} {approval}", thread: OtherThread));
        await Assert.That(host.Decisions.Count).IsEqualTo(0);
        _ = router.Receive(Delivery($"{command} {approval}"));
        _ = router.Receive(Delivery($"{command} {approval}"));
        await Assert.That(host.Decisions.Count).IsEqualTo(1);
        await Assert.That(host.Decisions[0]).IsEqualTo((task, Question, allow));
    }

    /// <summary>Users without approval permission do not receive usable permission tickets.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task ApprovalRequiresPermission()
    {
        var host = new FakeHost(_project);
        var router = new TeamsRouter(host, _tenant, [Grant(approve: false)]);
        _ = router.Receive(Delivery(SelectProject));
        _ = router.Receive(Delivery(StartTask));
        var task = host.Started[0].Task;
        host.Progress[task] = new("Waiting", false, string.Empty, [], Question, "Run a command");

        var updates = router.Updates();
        await Assert.That(Array.TrueForAll(updates, static update => string.IsNullOrEmpty(update.Reply.Approval))).IsTrue();
        _ = router.Receive(Delivery("approve question-1"));
        await Assert.That(host.Decisions.Count).IsEqualTo(0);
    }

    /// <summary>Unchanged progress is not repeatedly sent.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task UpdatesDoNotRepeatIdenticalProgress()
    {
        var host = new FakeHost(_project);
        var router = new TeamsRouter(host, _tenant, [Grant()]);
        _ = router.Receive(Delivery(SelectProject));
        _ = router.Receive(Delivery(StartTask));
        var task = host.Started[0].Task;
        host.Progress[task] = new("Distinct progress", false, string.Empty, []);

        var first = router.Updates();
        var second = router.Updates();
        await Assert.That(first.Length).IsEqualTo(1);
        await Assert.That(first[0].Route).IsEqualTo(_route);
        await Assert.That(second.Length).IsEqualTo(0);
    }

    /// <summary>Results require permission and follow-ups carry the finished predecessor.</summary>
    /// <param name="results">Whether the grant permits final results.</param>
    /// <returns>The test operation.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task CompletionRespectsResultsGrantAndFollowupUsesPrevious(bool results)
    {
        var host = new FakeHost(_project);
        var router = new TeamsRouter(host, _tenant, [Grant(results: results)]);
        _ = router.Receive(Delivery(SelectProject));
        _ = router.Receive(Delivery("start first request"));
        var previous = host.Started[0].Task;
        host.Progress[previous] = new("Finished", true, Answer, []);

        var updates = router.Updates();
        await Assert.That(Array.Exists(updates, static update => update.Reply.Text.Contains(Answer, StringComparison.Ordinal))).IsEqualTo(results);
        if (!results)
        {
            var status = router.Receive(Delivery("status"));
            await Assert.That(status?.Text.Contains(Answer, StringComparison.Ordinal) == true).IsFalse();
        }

        _ = router.Receive(Delivery("followup next request"));
        await Assert.That(host.Started.Count).IsEqualTo(TwoCalls);
        await Assert.That(host.Started[1].Previous).IsEqualTo(previous);
        await Assert.That(host.Started[1].Prompt).IsEqualTo("next request");
    }

    /// <summary>Creates a project grant.</summary>
    /// <param name="user">Granted user.</param>
    /// <param name="approve">Whether approval is permitted.</param>
    /// <param name="results">Whether results are permitted.</param>
    /// <param name="channels">Whether channels are permitted.</param>
    /// <returns>The project grant.</returns>
    private TeamsGrant Grant(Guid? user = null, bool approve = true, bool results = true, bool channels = true) =>
        new(user ?? _user, _project, true, true, approve, results, true, channels);

    /// <summary>Creates a delivery with independently adjustable scope.</summary>
    /// <param name="text">Command text.</param>
    /// <param name="tenant">Tenant identity.</param>
    /// <param name="user">User identity.</param>
    /// <param name="conversation">Conversation identity.</param>
    /// <param name="thread">Thread identity.</param>
    /// <param name="channel">Whether the scope is public.</param>
    /// <returns>The inbound delivery.</returns>
    private TeamsDelivery Delivery(string text, Guid? tenant = null, Guid? user = null, string conversation = "channel-1", string thread = "thread-1", bool channel = false) =>
        new(_route, new(Guid.NewGuid().ToString(), tenant ?? _tenant, user ?? _user, conversation, thread, channel, text));

    /// <summary>Records host operations and exposes mutable progress.</summary>
    /// <param name="project">Configured project identity.</param>
    private sealed class FakeHost(Guid project) : ITeamsHost
    {
        /// <summary>Gets the number of project reads.</summary>
        internal int ProjectReads { get; private set; }

        /// <summary>Gets submitted tasks.</summary>
        internal List<(Guid Task, Guid Project, string Prompt, bool Memory, Guid Previous)> Started { get; } = [];

        /// <summary>Gets task progress fixtures.</summary>
        internal Dictionary<Guid, TeamsProgress> Progress { get; } = [];

        /// <summary>Gets inspected task identifiers.</summary>
        internal List<Guid> Inspected { get; } = [];

        /// <summary>Gets steering calls.</summary>
        internal List<(Guid Task, int Lane, string Message)> Steering { get; } = [];

        /// <summary>Gets permission decisions.</summary>
        internal List<(Guid Task, string ApprovalId, bool Allow)> Decisions { get; } = [];

        /// <inheritdoc />
        public TeamsProject[] Projects()
        {
            ProjectReads++;
            return [new(project, "Alpha")];
        }

        /// <inheritdoc />
        public Guid Start(Guid project, string prompt, bool memory, Guid previous)
        {
            var task = Guid.NewGuid();
            Started.Add((task, project, prompt, memory, previous));
            Progress[task] = new("Started", false, string.Empty, []);
            return task;
        }

        /// <inheritdoc />
        public TeamsProgress? Inspect(Guid task)
        {
            Inspected.Add(task);
            return Progress.GetValueOrDefault(task);
        }

        /// <inheritdoc />
        public bool Steer(Guid task, int lane, string message)
        {
            Steering.Add((task, lane, message));
            return true;
        }

        /// <inheritdoc />
        public bool Decide(Guid task, string approvalId, bool allow)
        {
            Decisions.Add((task, approvalId, allow));
            return true;
        }
    }
}
