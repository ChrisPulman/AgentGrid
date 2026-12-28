// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.App.Services.Remote;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Terminals;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises an explicitly selected disposable POSIX host using the production launcher.</summary>
internal sealed class LiveRemoteTests
{
    /// <summary>Pairs, reads a native repository and reconnects with the original credentials.</summary>
    /// <returns>The live checks.</returns>
    [Test]
    [Explicit]
    internal async Task ManagedTransport()
    {
        var name = Required("TARGET");
        var folder = Required("REPO");
        var binary = Required("BINARY");
        var wsl = OperatingSystem.IsWindows();
        if (wsl)
        {
            await Assert.That(await RemoteDiscovery.DistributionsAsync(CancellationToken.None)).Contains(name);
        }

        SavedHost? saved = null;
        using var manager = new RemoteManager(host => saved = host, id => saved?.Id == id ? saved : null);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var token = deadline.Token;
        await manager.ConnectAsync(wsl, name, binary, token);
        await Assert.That(saved).IsNotNull();
        await using var master = new TestMaster(saved!.ToEndpoint());
        await Wait.UntilAsync(() => master.State.State == LinkState.Online);
        var read = new ProjectCommand(ProjectAction.Read, folder);
        var answer = await HostCalls.RunProjectAsync(master.Link, read, token);
        await Assert.That(answer.State?.Branch).IsEqualTo("remote-fixture");
        if (!wsl)
        {
            await CheckTerminalAsync(master.Link, saved, folder, token);
        }

        await manager.StopAsync(saved.Id);
        await Wait.UntilAsync(() => master.State.State != LinkState.Online);
        manager.Restore(saved);
        await Wait.UntilAsync(() => master.State.State == LinkState.Online);
        var resumed = await HostCalls.RunProjectAsync(master.Link, read, token);
        await Assert.That(resumed.State?.Branch).IsEqualTo(answer.State!.Branch);
    }

    /// <summary>Verifies remote terminal access against the disposable loopback SSH fixture.</summary>
    /// <param name="link">Authenticated connection.</param>
    /// <param name="saved">Isolated profile.</param>
    /// <param name="folder">Disposable native checkout.</param>
    /// <param name="token">Deadline.</param>
    /// <returns>The terminal checks.</returns>
    private static async Task CheckTerminalAsync(NodeLink link, SavedHost saved, string folder, CancellationToken token)
    {
        var profile = Path.Combine(Required("STATE"), "node", "remote", saved.RemoteProfile.ToString("N"), "node");
        const int idBytes = 16;
        var request = new TerminalRequest("create") { SessionId = new(System.Security.Cryptography.RandomNumberGenerator.GetBytes(idBytes)), Folder = folder };
        await Assert.That((await HostCalls.TerminalAsync(link, request, token)).Error).IsNotEmpty();
        TerminalConsent.Set(profile, folder, Environment.MachineName, true);
        try
        {
            await Assert.That((await HostCalls.TerminalAsync(link, request, token)).Error).IsEmpty();
            var send = request with { Operation = "send", Sequence = 1, Input = "git branch --show-current > remote-check.txt\r" };
            _ = await HostCalls.TerminalAsync(link, send, token);
            var file = Path.Combine(folder, "remote-check.txt");
            await Wait.UntilAsync(() => File.Exists(file) && new FileInfo(file).Length > 0);
            await Assert.That((await File.ReadAllTextAsync(file, token)).Trim()).IsEqualTo("remote-fixture");
            _ = await HostCalls.TerminalAsync(link, request with { Operation = "close" }, token);
        }
        finally
        {
            TerminalConsent.Set(profile, folder, Environment.MachineName, false);
        }
    }

    /// <summary>Requires explicitly supplied disposable fixture details.</summary>
    /// <param name="key">Setting name.</param>
    /// <returns>The supplied value.</returns>
    /// <exception cref="InvalidOperationException">The fixture is missing.</exception>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static string Required(string key) => Environment.GetEnvironmentVariable($"AGENTGRID_REMOTE_{key}") ?? throw new InvalidOperationException(key);
}
