// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Memory;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises server setup, least privilege and the handover crash window.</summary>
internal sealed class MemoryProvisioningTests
{
    /// <summary>Approved storage fact.</summary>
    private const string Fact = "The observatory panels use cobalt ceramic insulation.";

    /// <summary>Trusted management actor.</summary>
    private const string Master = "Master";

    /// <summary>Search operation.</summary>
    private const string Recall = "recall";

    /// <summary>Small integrity checks must fail before extraction.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RefusesChangedArchive()
    {
        var bytes = "release"u8.ToArray();
        var digest = Convert.ToHexString(SHA512.HashData(bytes));
        MemoryInstaller.Verify(bytes, digest);
        bytes[0]++;
        await Assert.That(() => MemoryInstaller.Verify(bytes, digest)).Throws<InvalidDataException>();
    }

    /// <summary>Concurrent leader turns use a single installed program and a cancelled request cannot write.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ConcurrentProvisioningAndRevokedRun()
    {
        using var folder = new TestFolder();
        var programs = await Task.WhenAll(MemoryInstaller.EnsureAsync(default), MemoryInstaller.EnsureAsync(default));
        await Assert.That(programs[0]).IsEqualTo(programs[1]);
        await Assert.That(File.Exists(programs[0])).IsTrue();
        var binding = new MemoryBinding(Guid.NewGuid(), Guid.NewGuid(), 0, Guid.NewGuid());
        await using var authority = new TaskMemory(folder.Path, binding, TimeProvider.System);
        var empty = string.Empty;
        var request = new RunRequest(Guid.NewGuid(), "worker", "Example", empty, empty, PermissionLevel.AutoEdit, folder.Path, empty, "work", empty, Guid.NewGuid(), 0)
        { SharedMemory = true, MemoryBinding = binding };
        using var lifetime = new CancellationTokenSource();
        var call = authority.Bind(request, lifetime.Token);
        await lifetime.CancelAsync();
        await Assert.That(() => call("remember", Fact, default)).Throws<OperationCanceledException>();
        MemoryBinding[] forged = [binding with { Owner = Guid.NewGuid() }, binding with { Project = Guid.NewGuid() }, binding with { Generation = 1 }, binding with { Id = Guid.NewGuid() }];
        foreach (var item in forged)
        {
            var denied = authority.Bind(request with { MemoryBinding = item }, default);
            await Assert.That(() => denied(Recall, Fact, default)).Throws<IOException>();
        }

        await Assert.That(await authority.ExecuteAsync("status", string.Empty, Master, default)).Contains("Stored records: 0");
    }

    /// <summary>A crash between sealing and checkpoint delivery cannot revive the old writer or lose the last fact.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SealedHandoffSurvivesRestartBeforeDelivery()
    {
        using var folder = new TestFolder();
        var original = new MemoryBinding(Guid.NewGuid(), Guid.NewGuid(), 0, Guid.NewGuid());
        var next = original with { Owner = Guid.NewGuid(), Generation = 1 };
        var task = Guid.NewGuid();
        await using (var owner = new TaskMemory(folder.Path, original, TimeProvider.System))
        {
            _ = await owner.ExecuteAsync("remember", Fact, Master, default);
            _ = await owner.ReleaseAsync(next.Owner, task, default);
        }

        await using var restarted = new TaskMemory(folder.Path, original, TimeProvider.System);
        await Assert.That(restarted.PendingSuccessor).IsEqualTo(next.Owner);
        await Assert.That(restarted.PendingTask).IsEqualTo(task);
        await Assert.That(() => restarted.ReadRelease(Guid.NewGuid())).Throws<IOException>();
        await Assert.That(() => restarted.ExecuteAsync(Recall, Fact, Master, default)).Throws<IOException>();
        await using var successor = new TaskMemory(folder.Path, next, TimeProvider.System);
        successor.Restore(restarted.ReadRelease(next.Owner));
        await Assert.That(await successor.ExecuteAsync(Recall, "observatory panels", Master, default)).Contains(Fact);
    }
}
