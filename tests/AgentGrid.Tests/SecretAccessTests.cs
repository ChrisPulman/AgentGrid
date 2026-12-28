// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Credentials;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests authorization, live expiry and value-free auditing without reading a real vault.</summary>
internal sealed class SecretAccessTests
{
    /// <summary>Test source.</summary>
    private const string Keychain = "keychain";

    /// <summary>The public alias.</summary>
    private const string Alias = "AGENTGRID_SECRET_DOCS";

    /// <summary>The registered keychain label.</summary>
    private const string Reference = "synthetic-entry-key";

    /// <summary>The simulated value.</summary>
    private const string Sample = "synthetic-material-782";

    /// <summary>The marker requesting access for a single run.</summary>
    private const string Prompt = "Use {{secret:AGENTGRID_SECRET_DOCS}}";

    /// <summary>A denied request ends the task without retrying the provider or switching to another host.</summary>
    /// <returns>The paired task lifetime.</returns>
    [Test]
    internal async Task DeniedRunIsTerminal()
    {
        await using var grid = await TestGrid.StartAsync("Leader", "Alternate");
        using var folder = new TestFolder();
        var master = grid.Masters[0];
        var node = grid.Nodes[0];
        var project = new ProjectInfo(Guid.NewGuid(), "Docs", string.Empty, [new(node.Settings.Id, folder.Path), new(grid.Nodes[1].Settings.Id, folder.Path)]);
        var request = grid.Create(Prompt, [0, 1], []) with { Project = project };
        new SecretRegistry(node.Folder).Allow(project.Id, string.Empty, new(Alias, Keychain, Reference, TimeProvider.System.GetUtcNow().AddMinutes(1)));
        _ = master.Link.StartTask(request);
        await Wait.UntilAsync(() => master.Observer.Approval > 0);
        master.Link.ResolveApproval(request.TaskId, master.Observer.Approval, new(IsAllowed: false, []));
        await master.ReachAsync(request.TaskId, RunPhase.Failed);
        await Assert.That(master.Observer.GetMessage(request.TaskId)).Contains("request denied");
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(0);
        await Assert.That(grid.Nodes[1].Driver.Requests.Count).IsEqualTo(0);
    }

    /// <summary>Checks actual approval, delivery, metadata-only audit and revoked access.</summary>
    /// <returns>The operation.</returns>
    [Test]
    internal async Task UsesPrivateGrant()
    {
        using var folder = new TestFolder();
        var request = Create();
        var registry = new SecretRegistry(folder.Path);
        var access = Grant(folder.Path, request);
        var shield = await access.OpenAsync(false, AllowAsync, static (_, key, _) => Task.FromResult(key == Reference ? Sample : string.Empty), CancellationToken.None);
        var process = new ProcessStartInfo();
        shield!.Apply(process);
        await Assert.That(process.Environment[Alias]).IsEqualTo(Sample);
        await Assert.That(request.Prompt).IsEqualTo(Prompt);
        var entries = Directory.GetFiles(Path.Combine(folder.Path, "secret-audit"));
        await Assert.That(entries.Length).IsGreaterThan(0);
        foreach (var path in entries)
        {
            var line = await File.ReadAllTextAsync(path);
            await Assert.That(line).Contains(Alias);
            await Assert.That(line.Contains(Reference, StringComparison.Ordinal)).IsFalse();
            await Assert.That(line.Contains(Sample, StringComparison.Ordinal)).IsFalse();
        }

        registry.Revoke(request.ToolProjectId, string.Empty, Alias);
        await Assert.That(access.RequireCurrent).Throws<InvalidOperationException>();
    }

    /// <summary>Denial, absent authorization and cloud dispatch must never contact a vault.</summary>
    /// <param name="cloud">Hosted provider flag.</param>
    /// <param name="consent">Whether a human would approve.</param>
    /// <returns>The operation.</returns>
    [Test]
    [Arguments(true, true)]
    [Arguments(false, false)]
    internal async Task RefusesBeforeLookup(bool cloud, bool consent)
    {
        using var folder = new TestFolder();
        var access = Grant(folder.Path, Create());
        var calls = 0;
        await Assert.That(() => access.OpenAsync(
            cloud,
            (_, _) => Task.FromResult(consent),
            (_, _, _) =>
            {
                calls++;
                return Task.FromResult(Sample);
            },
            CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(calls).IsEqualTo(0);
    }

    /// <summary>A changed grant invalidates an approval even when its public name is unchanged.</summary>
    /// <returns>The operation.</returns>
    [Test]
    internal async Task RechecksAfterResolution()
    {
        using var folder = new TestFolder();
        var request = Create();
        var access = Grant(folder.Path, request);
        await Assert.That(() => access.OpenAsync(
            false,
            AllowAsync,
            (_, _, _) =>
            {
                new SecretRegistry(folder.Path).Revoke(request.ToolProjectId, string.Empty, Alias);
                return Task.FromResult(Sample);
            },
            CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Verifies a grant expires even while an approval is pending.</summary>
    /// <returns>The decision.</returns>
    [Test]
    internal async Task ExpiresDuringApproval()
    {
        using var folder = new TestFolder();
        var request = Create();
        var clock = new ManualTime();
        var owner = Secrets.Hash(new NodeStore(folder.Path).LoadLocalToken());
        new SecretRegistry(folder.Path, clock).Allow(request.ToolProjectId, string.Empty, new(Alias, Keychain, Reference, clock.GetUtcNow().AddMinutes(1)));
        var access = new SecretAccess(folder.Path, owner, request, clock);
        var contacted = false;
        await Assert.That(() => access.OpenAsync(
            false,
            (_, _) =>
            {
                clock.Advance(TimeSpan.FromMinutes(1));
                return Task.FromResult(true);
            },
            (_, _, _) =>
            {
                contacted = true;
                return Task.FromResult(Sample);
            },
            CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(contacted).IsFalse();
    }

    /// <summary>Missing and failed values never return provider diagnostics or record them.</summary>
    /// <param name="missing">Whether the provider returns no value.</param>
    /// <returns>The safe refusal.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task RefusesUnsafeResults(bool missing)
    {
        using var folder = new TestFolder();
        var access = Grant(folder.Path, Create());
        var error = await Assert.That(() => access.OpenAsync(
            false,
            AllowAsync,
            (_, _, _) => missing ? Task.FromResult(string.Empty) : throw new IOException(Sample),
            CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(error!.ToString().Contains(Sample, StringComparison.Ordinal)).IsFalse();
        foreach (var file in Directory.GetFiles(Path.Combine(folder.Path, "secret-audit")))
        {
            await Assert.That((await File.ReadAllTextAsync(file)).Contains(Sample, StringComparison.Ordinal)).IsFalse();
        }
    }

    /// <summary>Validates distinct explicit names and fails closed on malformed input.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task ParsesReferences()
    {
        await Assert.That(SecretRequest.Read(Prompt + Prompt).Length).IsEqualTo(1);
        await Assert.That(SecretRequest.Read(Alias).Length).IsEqualTo(0);
        await Assert.That(static () => SecretRequest.Read("{{secret:PATH}}")).Throws<InvalidOperationException>();
        await Assert.That(static () => SecretRequest.Read("{{secret:AGENTGRID_SECRET_BAD")).Throws<InvalidOperationException>();
    }

    /// <summary>Creates a synthetic project turn.</summary>
    /// <returns>The request.</returns>
    private static RunRequest Create() => new(Guid.NewGuid(), "id", "agent", string.Empty, string.Empty, PermissionLevel.Full, string.Empty, string.Empty, Prompt, string.Empty, Guid.NewGuid(), 1)
    {
        ToolProjectId = Guid.NewGuid(),
    };

    /// <summary>Registers a local test credential.</summary>
    /// <param name="folder">Isolated node.</param>
    /// <param name="request">The turn.</param>
    /// <returns>The scoped access check.</returns>
    private static SecretAccess Grant(string folder, RunRequest request)
    {
        var hash = Secrets.Hash(new NodeStore(folder).LoadLocalToken());
        new SecretRegistry(folder).Allow(request.ToolProjectId, string.Empty, new(Alias, Keychain, Reference, TimeProvider.System.GetUtcNow().AddMinutes(1)));
        return new(folder, hash, request, TimeProvider.System);
    }

    /// <summary>Approves only the public name.</summary>
    /// <param name="activity">Approval displayed to the Master.</param>
    /// <param name="token">Run lifetime.</param>
    /// <returns>Whether the alias was displayed safely.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static Task<bool> AllowAsync(RunActivity activity, CancellationToken token) =>
        Task.FromResult(!token.IsCancellationRequested && activity.Detail.Contains(Alias, StringComparison.Ordinal) && !activity.Detail.Contains(Reference, StringComparison.Ordinal));
}
