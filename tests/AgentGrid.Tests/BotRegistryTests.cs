// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks private bot persistence and refusal of ambiguous authority.</summary>
internal sealed class BotRegistryTests
{
    /// <summary>A test caller credential.</summary>
    private const string Caller = "caller";

    /// <summary>A test owner credential.</summary>
    private const string Owner = "owner";

    /// <summary>Persists ownership, approved settings, revocation and execution history.</summary>
    /// <returns>The durable roundtrip checks.</returns>
    [Test]
    internal async Task RetainsApprovedSettingsAndHistory()
    {
        using var folder = new TestFolder();
        var registry = new BotRegistry(folder.Path);
        await Assert.That(registry.Load()).IsEmpty();
        var entry = Entry();
        var run = new BotRun(entry.Definition.Id, Guid.NewGuid(), TimeProvider.System.GetUtcNow(), Secrets.Hash(Caller), folder.Path, "Completed", false);
        registry.Save([entry with { Revoked = true, Runs = [run] }]);
        var restored = new BotRegistry(folder.Path).Load();
        await Assert.That(restored).HasSingleItem();
        await Assert.That(restored[0].Owner).IsEqualTo(entry.Owner);
        await Assert.That(restored[0].Definition.Id).IsEqualTo(entry.Definition.Id);
        await Assert.That(restored[0].Definition.Persona).IsEqualTo(entry.Definition.Persona);
        await Assert.That(restored[0].Definition.Callers).Contains(Secrets.Hash(Caller));
        await Assert.That(restored[0].Revoked).IsTrue();
        await Assert.That(restored[0].Runs[0]).IsEqualTo(run);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var mode = File.GetUnixFileMode(Path.Combine(folder.Path, "bots.json"));
        await Assert.That(mode & (UnixFileMode.GroupRead | UnixFileMode.OtherRead)).IsEqualTo(UnixFileMode.None);
    }

    /// <summary>Rejects an entire replacement before altering the previous registry.</summary>
    /// <param name="invalid">The malformed replacement.</param>
    /// <returns>The atomic refusal checks.</returns>
    [Test]
    [Arguments("duplicate")]
    [Arguments(Caller)]
    [Arguments(Owner)]
    [Arguments("run")]
    [Arguments("limit")]
    internal async Task RefusesInvalidReplacement(string invalid)
    {
        using var folder = new TestFolder();
        var registry = new BotRegistry(folder.Path);
        var entry = Entry();
        registry.Save([entry]);
        var replacement = invalid switch
        {
            "duplicate" => [entry, entry],
            Caller => [entry with { Definition = entry.Definition with { Callers = ["not-a-hash"] } }],
            Owner => [entry with { Owner = string.Empty }],
            "run" => [entry with { Runs = [new(Guid.NewGuid(), Guid.NewGuid(), TimeProvider.System.GetUtcNow(), Secrets.Hash(Caller), folder.Path, "Running", true)] }],
            _ => new BotRegistryEntry[BotRegistry.MaximumBots + 1],
        };
        await Assert.That(() => registry.Save(replacement)).Throws<InvalidDataException>();
        var retained = registry.Load();
        await Assert.That(retained).HasSingleItem();
        await Assert.That(retained[0].Definition.Id).IsEqualTo(entry.Definition.Id);
    }

    /// <summary>Refuses malformed or oversized on-disk data without silently enabling bots.</summary>
    /// <returns>The corrupt-storage checks.</returns>
    [Test]
    internal async Task RejectsCorruptStorage()
    {
        using var folder = new TestFolder();
        var registry = new BotRegistry(folder.Path);
        var path = Path.Combine(folder.Path, "bots.json");
        await File.WriteAllTextAsync(path, "{broken");
        await Assert.That(() => registry.Load()).Throws<InvalidDataException>();
        const int oversized = (4 * 1024 * 1024) + 1;
        await using (var stream = File.OpenWrite(path))
        {
            stream.SetLength(oversized);
        }

        await Assert.That(() => registry.Load()).Throws<InvalidDataException>();
        registry.Save([]);
        await Assert.That(registry.Load()).IsEmpty();
    }

    /// <summary>Constructs one fully scoped definition without contacting providers.</summary>
    /// <returns>The approved local settings.</returns>
    private static BotRegistryEntry Entry()
    {
        var host = Guid.NewGuid();
        var project = new ProjectInfo(Guid.NewGuid(), "Project", string.Empty, [new(host, Path.GetTempPath())]);
        var agent = new NodeProfile(host, "test-agent", "Test agent", string.Empty, string.Empty, PermissionLevel.ReadOnly, string.Empty, string.Empty);
        var bot = new BotDefinition(Guid.NewGuid(), "Build helper", "Check project health", "Run tests", project, agent, false, [Secrets.Hash(Caller)], null);
        return new(Secrets.Hash(Owner), bot, false, []);
    }
}
