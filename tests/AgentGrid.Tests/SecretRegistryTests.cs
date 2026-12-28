// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Security;
using AgentGrid.Engine.Credentials;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks durable metadata and live paired project scope.</summary>
internal sealed class SecretRegistryTests
{
    /// <summary>Reserved environment key.</summary>
    private const string Name = "AGENTGRID_SECRET_TEST";

    /// <summary>Opaque reference.</summary>
    private const string Reference = "owner/reference";

    /// <summary>Approved provider.</summary>
    private const string Provider = "aws";

    /// <summary>Checks isolated projects and identities, replacement and revocation.</summary>
    /// <returns>Scope checks.</returns>
    [Test]
    internal async Task ProjectAndPairScope()
    {
        using var folder = new TestFolder();
        var nodes = new NodeStore(folder.Path);
        var local = Secrets.Hash(nodes.LoadLocalToken());
        var paired = Secrets.Hash(Secrets.CreateToken());
        const string master = "paired";
        nodes.SaveMasters([new(master, paired, DateTimeOffset.UnixEpoch)]);
        var project = Guid.NewGuid();
        var registry = new SecretRegistry(folder.Path);
        var grant = new SecretGrant(Name, Provider, Reference, TimeProvider.System.GetUtcNow().AddHours(1));
        await Assert.That(registry.List(project, local)).IsEmpty();
        registry.Allow(project, string.Empty, grant);
        await Assert.That(new SecretRegistry(folder.Path).List(project, local)).IsEquivalentTo(new[] { grant });
        await Assert.That(registry.List(Guid.NewGuid(), local)).IsEmpty();
        await Assert.That(registry.List(project, paired)).IsEmpty();
        registry.Allow(project, master, grant);
        nodes.SaveMasters([]);
        await Assert.That(registry.List(project, paired)).IsEmpty();
        registry.Allow(project, string.Empty, grant with { Reference = "replacement" });
        await Assert.That(registry.List(project, local)[0].Reference).IsEqualTo("replacement");
        registry.Revoke(project, string.Empty, Name);
        registry.Revoke(project, string.Empty, Name);
        await Assert.That(registry.List(project, local)).IsEmpty();
    }

    /// <summary>Rejects invalid names, providers, references, lifetime and project selection.</summary>
    /// <returns>Validation checks.</returns>
    [Test]
    internal async Task RejectInvalidMetadata()
    {
        using var folder = new TestFolder();
        _ = new NodeStore(folder.Path).LoadLocalToken();
        var registry = new SecretRegistry(folder.Path);
        var project = Guid.NewGuid();
        var grant = new SecretGrant(Name, Provider, Reference, TimeProvider.System.GetUtcNow().AddHours(1));
        const int beyondMaximumDays = 2;
        var invalid = new[]
        {
            grant with { Name = "PATH" },
            grant with { Name = "AGENTGRID_SECRET_lower" },
            grant with { Name = "AGENTGRID_SECRET_" },
            grant with { Source = "env" },
            grant with { Reference = string.Empty },
            grant with { Reference = "line\nvalue" },
            grant with { Expires = DateTimeOffset.UnixEpoch },
            grant with { Expires = TimeProvider.System.GetUtcNow().AddDays(beyondMaximumDays) },
        };
        foreach (var item in invalid)
        {
            await Assert.That(() => registry.Allow(project, string.Empty, item)).Throws<ArgumentException>();
        }

        await Assert.That(() => registry.Allow(Guid.Empty, string.Empty, grant)).Throws<ArgumentException>();
        await Assert.That(() => registry.Revoke(project, string.Empty, "PATH")).Throws<ArgumentException>();
        await Assert.That(() => registry.Allow(project, "missing", grant)).Throws<ArgumentException>();
    }

    /// <summary>Corrupt inventories close access and expired entries remain available for caller checks.</summary>
    /// <returns>Storage checks.</returns>
    [Test]
    internal async Task BoundedCorruptAndExpiredInventory()
    {
        using var folder = new TestFolder();
        var owner = Secrets.Hash(new NodeStore(folder.Path).LoadLocalToken());
        var project = Guid.NewGuid();
        var registry = new SecretRegistry(folder.Path);
        registry.Allow(project, string.Empty, new(Name, Provider, Reference, TimeProvider.System.GetUtcNow().AddHours(1)));
        var path = Path.Combine(folder.Path, "secret-consents", Secrets.Hash($"{project:D}\0{owner}"));
        var encoded = Convert.ToBase64String("owner/reference"u8);
        var expired = $"{Name}\t{Provider}\t{encoded}\t1970-01-01T00:00:00.0000000+00:00\n";
        await File.WriteAllTextAsync(path, $"1\n{expired}");
        await Assert.That(registry.List(project, owner)[0].Expires).IsEqualTo(DateTimeOffset.UnixEpoch);
        var corrupt = new[] { string.Empty, "2\n", "1\nbad\n", $"1\n{expired}{expired}", $"1\n{Name}\t{Provider}\t!\t1970-01-01T00:00:00.0000000+00:00\n" };
        foreach (var text in corrupt)
        {
            await File.WriteAllTextAsync(path, text);
            await Assert.That(registry.List(project, owner)).IsEmpty();
        }

        const int oversized = 65_537;
        await File.WriteAllTextAsync(path, new string('x', oversized));
        await Assert.That(registry.List(project, owner)).IsEmpty();
        await Assert.That(registry.List(project, "invalid")).IsEmpty();
        await Assert.That(registry.List(Guid.Empty, owner)).IsEmpty();
    }
}
