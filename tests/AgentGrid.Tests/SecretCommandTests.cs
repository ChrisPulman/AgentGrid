// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Credentials;
using AgentGrid.Engine.Settings;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks host-owner reference registration without disclosing reference inputs.</summary>
internal sealed class SecretCommandTests
{
    /// <summary>Owner approval action.</summary>
    private const string Allow = "allow";

    /// <summary>Owner revocation action.</summary>
    private const string Revoke = "revoke";

    /// <summary>Reserved test environment key.</summary>
    private const string Name = "AGENTGRID_SECRET_TEST";

    /// <summary>Owner-entered provider reference.</summary>
    private const string Reference = "owner/reference";

    /// <summary>Checks local and named paired approval, metadata output and revocation.</summary>
    /// <returns>Command checks.</returns>
    [Test]
    internal async Task OwnerReferenceCommands()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        var owner = Secrets.Hash(store.LoadLocalToken());
        var project = Guid.NewGuid();
        var id = project.ToString("D", CultureInfo.InvariantCulture);
        await using var output = new StringWriter(CultureInfo.InvariantCulture);
        await Assert.That(await SecretCommand.RunAsync([Allow, id, Name, "aws", Reference, "60"], output, folder.Path)).IsEqualTo(0);
        await Assert.That(new SecretRegistry(folder.Path).List(project, owner)[0].Reference).IsEqualTo(Reference);
        await Assert.That(await SecretCommand.RunAsync(["list", id], output, folder.Path)).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains(Name);
        await Assert.That(output.ToString().Contains(Reference, StringComparison.Ordinal)).IsFalse();
        await Assert.That(await SecretCommand.RunAsync([Revoke, id, Name], output, folder.Path)).IsEqualTo(0);
        await Assert.That(await SecretCommand.RunAsync(["list", id], output, folder.Path)).IsEqualTo(0);
        var paired = Secrets.Hash(Secrets.CreateToken());
        const string master = "paired";
        store.SaveMasters([new(master, paired, DateTimeOffset.UnixEpoch)]);
        await Assert.That(await SecretCommand.RunAsync([Allow, id, Name, "op", Reference, "1", master], output, folder.Path)).IsEqualTo(0);
        await Assert.That(new SecretRegistry(folder.Path).List(project, paired)).IsNotEmpty();
        await Assert.That(new SecretRegistry(folder.Path).List(project, owner)).IsEmpty();
        await Assert.That(await SecretCommand.RunAsync([Revoke, id, Name, master], output, folder.Path)).IsEqualTo(0);
    }

    /// <summary>Malformed arguments, invalid expiry and unknown identities cannot register references.</summary>
    /// <returns>Validation checks.</returns>
    [Test]
    internal async Task RejectInvalidCommands()
    {
        using var folder = new TestFolder();
        _ = new NodeStore(folder.Path).LoadLocalToken();
        var id = Guid.NewGuid().ToString("D", CultureInfo.InvariantCulture);
        string[][] invalid =
        [
            [], ["unknown"], ["list"], ["list", "invalid"], ["list", id, string.Empty],
            ["list", id, "missing"], [Revoke, id, "PATH"],
            [Allow, id, Name, "aws", Reference, "0"],
            [Allow, id, Name, "aws", Reference, "1441"],
            [Allow, id, Name, "aws", Reference, "invalid"],
            [Allow, id, Name, "env", Reference, "1"],
        ];
        foreach (var args in invalid)
        {
            await using var output = new StringWriter(CultureInfo.InvariantCulture);
            await Assert.That(await SecretCommand.RunAsync(args, output, folder.Path)).IsEqualTo(1);
            await Assert.That(output.ToString().Contains(Reference, StringComparison.Ordinal)).IsFalse();
        }
    }
}
