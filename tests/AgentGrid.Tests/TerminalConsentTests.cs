// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.Settings;
using AgentGrid.Engine.Terminals;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks locally owned, project-specific terminal consent.</summary>
internal sealed class TerminalConsentTests
{
    /// <summary>The paired Master.</summary>
    private const string Alice = "Alice";

    /// <summary>Local grants remain specific to the project and can be revoked.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LocalGrantIsProjectSpecificAndRevocable()
    {
        using var folder = new TestFolder();
        var node = Canonical(folder.Path);
        var first = Directory.CreateDirectory(Path.Combine(node, "first")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(node, "second")).FullName;
        var store = new NodeStore(node);
        var local = Secrets.Hash(store.LoadLocalToken());
        await Assert.That(TerminalConsent.Allows(node, first, local)).IsFalse();
        TerminalConsent.Set(node, first, string.Empty, allowed: true);
        await Assert.That(TerminalConsent.Allows(node, first + Path.DirectorySeparatorChar, local)).IsTrue();
        await Assert.That(TerminalConsent.Allows(node, second, local)).IsFalse();
        TerminalConsent.Set(node, first, string.Empty, allowed: false);
        await Assert.That(TerminalConsent.Allows(node, first, local)).IsFalse();
    }

    /// <summary>Pairing removal immediately invalidates an independently stored grant.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PairedGrantRequiresTheSameLiveCredential()
    {
        using var folder = new TestFolder();
        var node = Canonical(folder.Path);
        var project = Directory.CreateDirectory(Path.Combine(node, "project")).FullName;
        var store = new NodeStore(node);
        var first = Secrets.Hash(Secrets.CreateToken());
        var second = Secrets.Hash(Secrets.CreateToken());
        store.SaveMasters([new(Alice, first, DateTimeOffset.UnixEpoch), new("Bob", second, DateTimeOffset.UnixEpoch)]);
        TerminalConsent.Set(node, project, Alice, allowed: true);
        await Assert.That(TerminalConsent.Allows(node, project, first)).IsTrue();
        await Assert.That(TerminalConsent.Allows(node, project, second)).IsFalse();
        store.SaveMasters([new("Bob", second, DateTimeOffset.UnixEpoch)]);
        await Assert.That(TerminalConsent.Allows(node, project, first)).IsFalse();
    }

    /// <summary>Unknown and ambiguous names never choose a different master.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MissingAndAmbiguousMastersAreRejected()
    {
        using var folder = new TestFolder();
        var node = Canonical(folder.Path);
        var store = new NodeStore(node);
        store.SaveMasters([new(Alice, Secrets.Hash(Secrets.CreateToken()), DateTimeOffset.UnixEpoch), new("alice", Secrets.Hash(Secrets.CreateToken()), DateTimeOffset.UnixEpoch)]);
        await Assert.That(() => TerminalConsent.Set(node, node, Alice, allowed: true)).Throws<ArgumentException>();
        await Assert.That(() => TerminalConsent.Set(node, node, "unknown", allowed: true)).Throws<ArgumentException>();
        await Assert.That(() => TerminalConsent.Set(node, ".", string.Empty, allowed: true)).Throws<ArgumentException>();
        await Assert.That(() => TerminalConsent.Set(node, Path.Combine(node, "..", Path.GetFileName(node)), string.Empty, allowed: true)).Throws<ArgumentException>();
    }

    /// <summary>A malformed grant or damaged pairing record never permits access.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DamagedRecordsFailClosed()
    {
        using var folder = new TestFolder();
        var node = Canonical(folder.Path);
        var hash = Secrets.Hash(Secrets.CreateToken());
        var store = new NodeStore(node);
        store.SaveMasters([new(Alice, hash, DateTimeOffset.UnixEpoch)]);
        TerminalConsent.Set(node, node, Alice, allowed: true);
        var grant = Directory.GetFiles(Path.Combine(node, "terminal-consents"))[0];
        await File.WriteAllTextAsync(grant, "invalid");
        await Assert.That(TerminalConsent.Allows(node, node, hash)).IsFalse();
        TerminalConsent.Set(node, node, Alice, allowed: true);
        await File.WriteAllTextAsync(Path.Combine(node, "masters.json"), "{");
        await Assert.That(TerminalConsent.Allows(node, node, hash)).IsFalse();
    }

    /// <summary>A linked project path never inherits the target's grant.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LinkedProjectIsRejected()
    {
        using var folder = new TestFolder();
        var node = Canonical(folder.Path);
        var target = Directory.CreateDirectory(Path.Combine(node, "project")).FullName;
        var link = Path.Combine(node, "alias");
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in new[] { "/d", "/c", "mklink", "/J", link, target })
            {
                start.ArgumentList.Add(argument);
            }

            var result = await ToolProcess.RunAsync(start, CancellationToken.None);
            await Assert.That(result.Code).IsEqualTo(0);
        }
        else
        {
            _ = Directory.CreateSymbolicLink(link, target);
        }

        var hash = Secrets.Hash(new NodeStore(node).LoadLocalToken());
        TerminalConsent.Set(node, target, string.Empty, allowed: true);
        await Assert.That(TerminalConsent.Allows(node, link, hash)).IsFalse();
        await Assert.That(() => TerminalConsent.Set(node, link, string.Empty, allowed: true)).Throws<ArgumentException>();
    }

    /// <summary>Uses physical temporary paths on systems with a linked temporary root.</summary>
    /// <param name="path">The owned directory.</param>
    /// <returns>The physical path.</returns>
    private static string Canonical(string path)
    {
        var directory = new DirectoryInfo(path);
        if (directory.Parent is not { } parent)
        {
            return directory.FullName;
        }

        return directory.ResolveLinkTarget(returnFinalTarget: true) is { } target
            ? target.FullName
            : Path.Combine(Canonical(parent.FullName), directory.Name);
    }
}
