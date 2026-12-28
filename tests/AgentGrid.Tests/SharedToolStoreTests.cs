// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Settings;
using AgentGrid.Engine.SharedTools;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises durable project tool snapshots and live revocation.</summary>
internal sealed class SharedToolStoreTests
{
    /// <summary>Test first identifier.</summary>
    private const string FirstName = "first";

    /// <summary>Test install identifier.</summary>
    private const string InstallName = "install";

    /// <summary>Test update identifier.</summary>
    private const string UpdateName = "update";

    /// <summary>Test rollback identifier.</summary>
    private const string RollbackName = "rollback";

    /// <summary>Installs independent snapshots and updates and rolls back with fresh revisions.</summary>
    /// <returns>The snapshot checks.</returns>
    [Test]
    internal async Task DurableCompareAndSwap()
    {
        using var folder = new TestFolder();
        var owner = Secrets.Hash(new NodeStore(folder.Path).LoadLocalToken());
        var project = Guid.NewGuid();
        var store = new SharedToolStore(folder.Path);
        var item = Server(FirstName, "read");
        store.Apply(project, owner, InstallName, item, Guid.Empty);
        item.Tools[0] = "changed";
        var first = store.List(project, owner)[0];
        await Assert.That(first.Tools[0]).IsEqualTo("read");
        await Assert.That(first.Revision).IsNotEqualTo(Guid.Empty);
        store.Apply(project, owner, UpdateName, first with { Version = "2" }, first.Revision);
        await Assert.That(() => store.Apply(project, owner, UpdateName, first, first.Revision)).Throws<InvalidOperationException>();
        var second = new SharedToolStore(folder.Path).List(project, owner)[0];
        await Assert.That(second.Version).IsEqualTo("2");
        store.Apply(project, owner, RollbackName, second, second.Revision);
        var rollback = store.List(project, owner)[0];
        await Assert.That(rollback.Version).IsEqualTo("1");
        await Assert.That(rollback.Revision).IsNotEqualTo(first.Revision);
        await Assert.That(rollback.Revision).IsNotEqualTo(second.Revision);
        rollback.Tools[0] = "changed";
        await Assert.That(store.List(project, owner)[0].Tools[0]).IsEqualTo("read");
    }

    /// <summary>Removal destroys rollback history and pairing revocation closes captured authority.</summary>
    /// <returns>The authority checks.</returns>
    [Test]
    internal async Task RemovalAndLivePairing()
    {
        using var folder = new TestFolder();
        var nodes = new NodeStore(folder.Path);
        var owner = Secrets.Hash(Secrets.CreateToken());
        nodes.SaveMasters([new("paired", owner, DateTimeOffset.UnixEpoch)]);
        var project = Guid.NewGuid();
        var store = new SharedToolStore(folder.Path);
        store.Apply(project, owner, InstallName, Server(FirstName, "read"), Guid.Empty);
        var item = store.List(project, owner)[0];
        await Assert.That(store.Active(project, owner, item.Name, item.Revision)).IsTrue();
        nodes.SaveMasters([]);
        await Assert.That(store.Active(project, owner, item.Name, item.Revision)).IsFalse();
        store.Apply(project, owner, "remove", item, item.Revision);
        await Assert.That(store.List(project, owner)).IsEmpty();
        await Assert.That(() => store.Apply(project, owner, RollbackName, item, item.Revision)).Throws<InvalidOperationException>();
        store.Apply(project, owner, InstallName, item, Guid.Empty);
        var installed = store.List(project, owner)[0];
        await Assert.That(() => store.Apply(project, owner, RollbackName, installed, installed.Revision)).Throws<InvalidOperationException>();
    }

    /// <summary>Rejects unsafe fields and duplicate tools without changing the last durable state.</summary>
    /// <returns>The validation checks.</returns>
    [Test]
    internal async Task InvalidInputPreservesState()
    {
        using var folder = new TestFolder();
        var owner = Secrets.Hash(new NodeStore(folder.Path).LoadLocalToken());
        var project = Guid.NewGuid();
        var store = new SharedToolStore(folder.Path);
        var item = Server(FirstName, "read");
        store.Apply(project, owner, InstallName, item, Guid.Empty);
        await Assert.That(() => store.Apply(project, owner, InstallName, Server("second", "READ"), Guid.Empty)).Throws<IOException>();
        await Assert.That(() => store.Apply(project, owner, InstallName, item with { Name = "agentgrid_memory" }, Guid.Empty)).Throws<ArgumentException>();
        await Assert.That(() => SharedToolStore.Validate(item with { Credential = "literal-secret" })).Throws<ArgumentException>();
        await Assert.That(() => SharedToolStore.Validate(item with { Url = "http://example.com/mcp" })).Throws<ArgumentException>();
        await Assert.That(() => SharedToolStore.Validate(item with { Url = "https://example.com/mcp?token=secret" })).Throws<ArgumentException>();
        await Assert.That(() => SharedToolStore.Validate(item with { Skill = "# skill" })).Throws<ArgumentException>();
        await Assert.That(() => store.List(Guid.Empty, owner)).Throws<ArgumentException>();
        await Assert.That(store.List(project, owner).Length).IsEqualTo(1);
        await Assert.That(store.List(Guid.NewGuid(), owner)).IsEmpty();
    }

    /// <summary>Rejects corrupted state and closes active execution without replacing it.</summary>
    /// <returns>The corruption checks.</returns>
    [Test]
    internal async Task CorruptionFailsClosed()
    {
        using var folder = new TestFolder();
        var owner = Secrets.Hash(new NodeStore(folder.Path).LoadLocalToken());
        var project = Guid.NewGuid();
        var store = new SharedToolStore(folder.Path);
        store.Apply(project, owner, InstallName, Server(FirstName, "read"), Guid.Empty);
        var item = store.List(project, owner)[0];
        var path = Directory.GetFiles(Path.Combine(folder.Path, "shared-tools"), "*.bin")[0];
        await File.WriteAllTextAsync(path, "corrupt");
        await Assert.That(() => store.List(project, owner)).Throws<InvalidDataException>();
        await Assert.That(store.Active(project, owner, item.Name, item.Revision)).IsFalse();
        await Assert.That(() => store.Apply(project, owner, InstallName, Server("second", "write"), Guid.Empty)).Throws<InvalidDataException>();
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo("corrupt");
    }

    /// <summary>Counts current and rollback markdown against the same durable byte budget.</summary>
    /// <returns>The bounded state checks.</returns>
    [Test]
    internal async Task CombinedSnapshotBudget()
    {
        const int maximumSkill = 16_000;
        const int initialSkills = 8;
        using var folder = new TestFolder();
        var owner = Secrets.Hash(new NodeStore(folder.Path).LoadLocalToken());
        var project = Guid.NewGuid();
        var store = new SharedToolStore(folder.Path);
        for (var index = 0; index < initialSkills; index++)
        {
            var skill = new SharedTool($"skill{index}", "1", string.Empty, string.Empty, new string('x', maximumSkill), [], Guid.Empty);
            store.Apply(project, owner, InstallName, skill, Guid.Empty);
        }

        var items = store.List(project, owner);
        foreach (var item in items)
        {
            store.Apply(project, owner, UpdateName, item with { Version = "2" }, item.Revision);
        }

        var extra = new SharedTool("extra", "1", string.Empty, string.Empty, new string('x', maximumSkill), [], Guid.Empty);
        await Assert.That(() => store.Apply(project, owner, InstallName, extra, Guid.Empty)).Throws<IOException>();
        await Assert.That(store.List(project, owner).Length).IsEqualTo(initialSkills);
    }

    /// <summary>Creates a valid server registration.</summary>
    /// <param name="name">The server name.</param>
    /// <param name="tool">The advertised tool.</param>
    /// <returns>The candidate registration.</returns>
    private static SharedTool Server(string name, string tool) => new(name, "1", "https://example.com/mcp", "AGENTGRID_MCP_TOKEN", string.Empty, [tool], Guid.Empty);
}
