// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Managed;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks managed configuration resolution and real paired provider admission.</summary>
internal sealed class ManagedPolicyTests
{
    /// <summary>Node-managed sources.</summary>
    private const string Managed = "managed";

    /// <summary>The machine layer.</summary>
    private const string Machine = "Machine";

    /// <summary>The owner policy document.</summary>
    private const string MachineFile = "machine.json";

    /// <summary>The most specific preference.</summary>
    private const string Local = "Local";

    /// <summary>Validates order, locks, monotonic capabilities and final node limits together.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task ResolvesAllLayers()
    {
        ManagedLayer[] layers =
        [
            new(Machine, """{"allowSecrets":false,"allowCloud":false,"locked":["allowCloud"],"defaultEffort":"medium"}"""),
            new("Remote", """{"expiresUtc":"2050-01-01T00:00:00Z","defaultEffort":"high","maxPermission":"AutoEdit"}""", true),
            new("User", """{"defaultEffort":"low"}"""),
            new("Project", """{"allowCloud":true,"allowSecrets":true,"maxPermission":"Full","defaultEffort":"high"}"""),
            new(Local, """{"defaultEffort":"medium"}"""),
        ];
        var report = new ManagedRules().Resolve(layers, PermissionLevel.Supervised, DateTimeOffset.UnixEpoch);
        var cloud = Get(report, ManagedRules.Cloud);
        await Assert.That(cloud.Locked).IsTrue();
        await Assert.That(cloud.Source).IsEqualTo(Machine);
        await Assert.That(cloud.Value).IsEqualTo(bool.FalseString);
        await Assert.That(Get(report, ManagedRules.Secrets).Value).IsEqualTo(bool.FalseString);
        await Assert.That(Get(report, ManagedRules.Permission).Value).IsEqualTo(nameof(PermissionLevel.Supervised));
        await Assert.That(Get(report, ManagedRules.Effort).Source).IsEqualTo(Local);
        await Assert.That(Get(report, ManagedRules.Effort).Value).IsEqualTo("medium");
    }

    /// <summary>Stale or ambiguous documents cannot produce a partial decision.</summary>
    /// <param name="json">Candidate source.</param>
    /// <returns>The assertion.</returns>
    [Test]
    [Arguments("{}")]
    [Arguments("""{"expiresUtc":"1970-01-01T00:00:00Z"}""")]
    [Arguments("""{"expiresUtc":"2100-01-01T00:00:00"}""")]
    [Arguments("""{"expiresUtc":"2100-01-01T00:00:00Z","extra":1}""")]
    [Arguments("""{"expiresUtc":"2100-01-01T00:00:00Z","allowCloud":true,"allowCloud":false}""")]
    [Arguments("""{"expiresUtc":"2100-01-01T00:00:00Z","locked":["maxPermission"]}""")]
    internal async Task RejectsInvalidRemote(string json) =>
        await Assert.That(() => ManagedDocument.Parse(new("Remote", json, true), DateTimeOffset.UnixEpoch)).Throws<InvalidOperationException>();

    /// <summary>Project data cannot declare owner locks.</summary>
    /// <returns>The assertion.</returns>
    [Test]
    internal async Task RejectsProjectLocks()
    {
        var layer = new ManagedLayer("Project", """{"allowSharedTools":false,"locked":["allowSharedTools"]}""");
        await Assert.That(() => ManagedDocument.Parse(layer, DateTimeOffset.UnixEpoch)).Throws<InvalidOperationException>();
    }

    /// <summary>Applies per-run security settings and reloads malformed policy with no stale fallback.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task BlocksUnsafeRuns()
    {
        using var folder = new TestFolder();
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(folder.Path, Managed)).FullName, MachineFile);
        await File.WriteAllTextAsync(file, """{"allowCloud":false,"allowSecrets":false,"allowSharedTools":false,"allowSharedMemory":false,"defaultEffort":"high","locked":["defaultEffort"]}""");
        var policy = new ManagedPolicy(folder.Path);
        var request = new RunRequest(Guid.NewGuid(), "provider", "app", string.Empty, "low", PermissionLevel.Supervised, folder.Path, string.Empty, "test", string.Empty, Guid.NewGuid(), 1);
        var admitted = await policy.AuthorizeAsync(request, false, CancellationToken.None);
        await Assert.That(admitted.Request.Effort).IsEqualTo("high");
        await Assert.That(admitted.Tools).IsFalse();
        await Assert.That(() => policy.AuthorizeAsync(request, true, CancellationToken.None)).Throws<InvalidOperationException>();
        var secret = request with { Prompt = "{{secret:AGENTGRID_SECRET_DOCS}}" };
        await Assert.That(() => policy.AuthorizeAsync(secret, false, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => policy.AuthorizeAsync(request with { SharedMemory = true }, false, CancellationToken.None)).Throws<InvalidOperationException>();
        await File.WriteAllTextAsync(file, "{");
        await Assert.That(() => policy.AuthorizeAsync(request, false, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Checks the node actually prevents the provider from starting.</summary>
    /// <returns>The task lifetime.</returns>
    [Test]
    internal async Task PairedRunCannotExceedMachineLimit()
    {
        await using var grid = await TestGrid.StartAsync("Policy host");
        var node = grid.Nodes[0];
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(node.Folder, Managed)).FullName, MachineFile);
        await File.WriteAllTextAsync(file, """{"maxPermission":"ReadOnly"}""");
        var master = grid.Masters[0];
        var request = grid.Create("Check documentation", [0], []);
        _ = master.Link.StartTask(request);
        await master.ReachAsync(request.TaskId, RunPhase.Failed);
        await Assert.That(master.Observer.GetMessage(request.TaskId)).Contains(ManagedRules.Permission);
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(0);
    }

    /// <summary>A machine veto stops an opted-in cloud memory run before provider execution.</summary>
    /// <param name="kind">Hosted provider identity.</param>
    /// <returns>The authenticated admission checks.</returns>
    [Test]
    [Arguments(AgentKind.Codex)]
    [Arguments(AgentKind.Copilot)]
    internal async Task MachineCanVetoCloudMemory(AgentKind kind)
    {
        await using var grid = new TestGrid();
        var node = new TestNode(new FakeSampler(), "Hosted jobs", kind, true);
        grid.Nodes.Add(node);
        var master = new TestMaster(node.Endpoint);
        grid.Masters.Add(master);
        await master.ReadyAsync(kind, Wait.Patience);
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(node.Folder, Managed)).FullName, MachineFile);
        await File.WriteAllTextAsync(file, """{"allowCloudMemory":false}""");
        var request = grid.Create("Check the release", [0], []);
        var shared = request with { SharedMemory = true, AllowCloudMemory = true };
        _ = master.Link.StartTask(shared);
        await master.ReachAsync(shared.TaskId, RunPhase.Failed);
        await Assert.That(master.Observer.GetMessage(shared.TaskId)).Contains(ManagedRules.Export);
        await Assert.That(node.Driver.Requests.IsEmpty).IsTrue();
        var ordinary = request with { TaskId = Guid.NewGuid() };
        _ = master.Link.StartTask(ordinary);
        await master.ReachAsync(ordinary.TaskId, RunPhase.Completed);
        await Assert.That(node.Driver.Requests).HasSingleItem();
        await Assert.That(node.Driver.Requests.ToArray()[0].MemoryEndpoint).IsEmpty();
    }

    /// <summary>Finds the named result.</summary>
    /// <param name="report">The effective policy.</param>
    /// <param name="name">The key.</param>
    /// <returns>The winning value.</returns>
    private static ManagedSetting Get(ManagedReport report, string name) => Array.Find(report.Settings, setting => setting.Name == name)!;
}
