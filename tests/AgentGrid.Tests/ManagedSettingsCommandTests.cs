// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks local effective managed settings inspection.</summary>
internal sealed class ManagedSettingsCommandTests
{
    /// <summary>Settings directory.</summary>
    private const string DirectoryName = "managed";

    /// <summary>Command action.</summary>
    private const string ActionName = "effective";

    /// <summary>A machine policy that locks the cloud setting.</summary>
    private const string MachinePolicy = "{\"allowCloud\":false,\"locked\":[\"allowCloud\"]}";

    /// <summary>The exit code for invalid command syntax.</summary>
    private const int UsageError = 2;

    /// <summary>Shows a machine-enforced value, its source, and lock state.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    internal async Task EffectiveShowsMachineValueAndLock()
    {
        using var node = new TestFolder();
        var managed = Directory.CreateDirectory(Path.Combine(node.Path, DirectoryName));
        await File.WriteAllTextAsync(Path.Combine(managed.FullName, "machine.json"), MachinePolicy);
        await using var output = new StringWriter(CultureInfo.InvariantCulture);
        var result = await ManagedSettingsCommand.RunAsync([ActionName], output, node.Path, CancellationToken.None);
        await Assert.That(result).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains("Status: Settings verified on this node.");
        await Assert.That(output.ToString()).Contains("Source: Machine");
        await Assert.That(output.ToString()).Contains("allowCloud = False; source: Machine; locked: True; Locked by Machine.");
    }

    /// <summary>Accepts the complete project scope and rejects malformed or ambiguous scope arguments.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    internal async Task EffectiveValidatesProjectScope()
    {
        using var node = new TestFolder();
        using var project = new TestFolder();
        var projectId = Guid.NewGuid();
        var id = projectId.ToString("D", CultureInfo.InvariantCulture);
        var local = Directory.CreateDirectory(Path.Combine(node.Path, DirectoryName, "local"));
        await File.WriteAllTextAsync(Path.Combine(local.FullName, $"{projectId:N}.json"), "{\"defaultEffort\":\"high\"}");
        await using var output = new StringWriter(CultureInfo.InvariantCulture);
        await Assert.That(await ManagedSettingsCommand.RunAsync([ActionName, id, project.Path], output, node.Path, CancellationToken.None)).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains("defaultEffort = high; source: Local;");
        string[][] invalid =
        [
            [], ["unknown"], [ActionName, id], [ActionName, "invalid", project.Path],
            [ActionName, Guid.Empty.ToString(), project.Path], [ActionName, id, "relative"],
            [ActionName, id, project.Path, "extra"],
        ];
        foreach (var args in invalid)
        {
            await Assert.That(await ManagedSettingsCommand.RunAsync(args, output, node.Path, CancellationToken.None)).IsEqualTo(UsageError);
        }
    }

    /// <summary>Routes settings requests through the node command dispatcher.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    internal async Task SettingsDispatchesToInspection()
    {
        await using var output = new StringWriter(CultureInfo.InvariantCulture);
        await Assert.That(await NodeCommands.RunAsync(["settings"], output)).IsEqualTo(UsageError);
        await Assert.That(output.ToString()).Contains("settings effective");
    }

    /// <summary>Reports invalid policy data without exposing file contents.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    internal async Task EffectiveRejectsInvalidPolicySafely()
    {
        using var node = new TestFolder();
        var managed = Directory.CreateDirectory(Path.Combine(node.Path, DirectoryName));
        const string secret = "private-policy-content";
        await File.WriteAllTextAsync(Path.Combine(managed.FullName, "machine.json"), secret);
        await using var output = new StringWriter(CultureInfo.InvariantCulture);
        await Assert.That(await ManagedSettingsCommand.RunAsync([ActionName], output, node.Path, CancellationToken.None)).IsEqualTo(1);
        await Assert.That(output.ToString()).DoesNotContain(secret);
        await Assert.That(output.ToString()).IsNotEmpty();
    }
}
