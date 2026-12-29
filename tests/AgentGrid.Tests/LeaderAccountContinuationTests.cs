// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks workspace and public progress continuity between selected accounts.</summary>
internal sealed class LeaderAccountContinuationTests
{
    /// <summary>The original leader's display name.</summary>
    private const string FirstName = "First";

    /// <summary>The number of selected accounts and expected physical turns.</summary>
    private const int AccountCount = 2;

    /// <summary>The latest retained public leader progress.</summary>
    private const string RecentProgress = "Most recent progress";

    /// <summary>Exhaustion transfers to the selected local account without reusing its predecessor's session.</summary>
    /// <returns>The transport checks.</returns>
    [Test]
    internal async Task SelectedLocalAccountContinuesPartialAnswer()
    {
        await using var node = new TestNode();
        node.Store.SaveSettings(node.Settings with
        {
            Agents = [.. node.Settings.Agents, new() { Kind = AgentKind.Claude, Name = "Second account", Path = "second-fake" }],
        });
        await node.RestartAsync();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        await Wait.UntilAsync(() => master.Catalog.Length == AccountCount);
        var first = new NodeProfile(node.Settings.Id, master.Catalog[0].Id, FirstName, string.Empty, string.Empty, PermissionLevel.Supervised, node.Folder, string.Empty);
        var second = first with { InstallationId = master.Catalog[1].Id, Name = "Second", Permission = PermissionLevel.ReadOnly };
        const string Progress = "Implemented parser; validate its edge cases next.";
        node.Driver.Progress = sink =>
        {
            var exhausted = node.Driver.Requests.ToArray()[^1].InstallationId == first.InstallationId;
            node.Driver.Failure = exhausted ? RunFailure.UsageLimit : RunFailure.None;
            if (exhausted)
            {
                sink.Text(OutputChannel.Answer, "Implemented parser; validate its edge cases next."u8);
            }
        };
        node.Driver.Answers.Enqueue("Validated and completed.");
        var task = new TaskRequest(Guid.NewGuid(), "Finish the parser", [first, second], [], string.Empty, string.Empty);
        _ = master.Link.StartTask(task);
        await master.ReachAsync(task.TaskId, RunPhase.Completed);
        var turns = node.Driver.Requests.ToArray();
        await Assert.That(turns.Length).IsEqualTo(AccountCount);
        await Assert.That(turns[1].InstallationId).IsEqualTo(second.InstallationId);
        await Assert.That(turns[1].WorkingDirectory).IsEqualTo(node.Folder);
        await Assert.That(turns[1].Permission).IsEqualTo(PermissionLevel.ReadOnly);
        await Assert.That(turns[1].SessionId).IsEmpty();
        await Assert.That(turns[1].Prompt).Contains(Progress);
    }

    /// <summary>Selected profile folders cannot be silently overridden during account continuation.</summary>
    /// <returns>The scope checks.</returns>
    [Test]
    internal async Task LocalContinuationRequiresSameSelectedWorkspace()
    {
        var first = new NodeProfile(Guid.NewGuid(), "first", FirstName, string.Empty, string.Empty, PermissionLevel.Supervised, "/work/one", string.Empty);
        var state = new TaskState { Request = new(Guid.NewGuid(), "Continue", [first], [], string.Empty, string.Empty) };
        await Assert.That(TaskRunner.CanContinueWorkspace(state, first with { InstallationId = "second" })).IsTrue();
        await Assert.That(TaskRunner.CanContinueWorkspace(state, first with { WorkingDirectory = "/work/two" })).IsFalse();
        await Assert.That(TaskRunner.CanContinueWorkspace(state, first with { Permission = PermissionLevel.AutoEdit })).IsFalse();
        await Assert.That(TaskRunner.CanContinueWorkspace(state, first with { Permission = PermissionLevel.ReadOnly })).IsTrue();
        await Assert.That(TaskRunner.CanContinueWorkspace(state, first with { WorkingDirectory = "/WORK/ONE/" })).IsEqualTo(OperatingSystem.IsWindows());
        await Assert.That(TaskRunner.CanContinueWorkspace(state, first with { WorkingDirectory = "\\work\\one\\" })).IsEqualTo(OperatingSystem.IsWindows());
    }

    /// <summary>Progress stays bounded and is supplied only to a new provider session.</summary>
    /// <returns>The prompt checks.</returns>
    [Test]
    internal async Task FreshLeaderGetsBoundedPublicProgress()
    {
        using var folder = new TestFolder();
        var leader = new NodeProfile(Guid.NewGuid(), "first", FirstName, string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty);
        var state = new TaskState
        {
            Request = new(Guid.NewGuid(), "Continue", [leader, leader with { InstallationId = "second" }], [], string.Empty, string.Empty),
            Session = "private-native-session",
            IsBriefed = true,
        };
        state.RememberLeaderAnswer(new('x', ConversationContext.MaxHistory));
        state.RememberLeaderAnswer($"{RecentProgress}{PlanParser.Fence}old-plan");
        state.RememberLeaderAnswer("password=example-value");
        state.SwitchTo(1);
        await using var hosts = new PeerHosts(
            new(leader.HostId, "Host", string.Empty, string.Empty, []),
            static () => new(["127.0.0.1"], 1, "none", "none"),
            new(new NodeStore(folder.Path)),
            static (_, _, _) => { },
            TimeProvider.System);
        var writer = new PromptWriter(state, hosts);
        await Assert.That(state.LeaderHistory.Length).IsLessThanOrEqualTo(ConversationContext.MaxHistory);
        await Assert.That(writer.WriteTurn()).Contains(RecentProgress);
        await Assert.That(writer.WriteTurn()).DoesNotContain("old-plan");
        await Assert.That(writer.WriteTurn()).DoesNotContain("example-value");
        await Assert.That(state.Session).IsEmpty();
        state.Session = "new-session";
        state.IsBriefed = true;
        await Assert.That(writer.WriteTurn()).DoesNotContain(RecentProgress);
    }
}
