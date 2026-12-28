// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using AgentGrid.Engine.Memory;

namespace AgentGrid.Tests;

/// <summary>Checks bounded directory transfer and failure atomicity.</summary>
internal sealed class MemoryTransferTests
{
    /// <summary>Expected store.db value.</summary>
    private const string StoreFile = "store.db";

    /// <summary>Expected source value.</summary>
    private const string SourceName = "source";

    /// <summary>Expected target value.</summary>
    private const string TargetValue = "target";

    /// <summary>System aliases must not allow following a user-controlled link below the temporary root.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsLinkedAncestorBelowTemporaryRoot()
    {
        using var folder = new Fakes.TestFolder();
        var target = Path.Combine(folder.Path, TargetValue);
        var link = Path.Combine(folder.Path, SourceName);
        _ = Directory.CreateDirectory(Path.Combine(target, StoreFile));
        try
        {
            _ = Directory.CreateSymbolicLink(link, target);
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
        {
            Skip.When(true, "Creating symbolic links requires Windows developer mode or administrator rights.");
        }

        await Assert.That(() => MemoryTransfer.Capture(Path.Combine(link, StoreFile))).Throws<InvalidDataException>();
    }

    /// <summary>Even an envelope with a valid digest cannot escape the destination.</summary>
    /// <returns>A task that completes after the assertions.</returns>
    [Test]
    internal async Task RejectsTraversalBeforePublishing()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(root);
        try
        {
            await using var stream = new MemoryStream();
            await using var writer = new BinaryWriter(stream);
            writer.Write(0x314D4741);
            writer.Write(false);
            writer.Write("../escaped.db");
            writer.Write(0);
            writer.Write(SHA256.HashData(stream.ToArray()));
            var target = Path.Combine(root, TargetValue);
            await Assert.That(() => MemoryTransfer.Restore(target, stream.ToArray())).Throws<InvalidDataException>();
            await Assert.That(Directory.Exists(target)).IsFalse();
            await Assert.That(File.Exists(Path.Combine(root, "escaped.db"))).IsFalse();
            await Assert.That(Directory.GetFileSystemEntries(root).Length).IsEqualTo(0);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>Nested files and empty directories survive transfer without replacing existing stores on replay.</summary>
    /// <returns>A task that completes after the assertions.</returns>
    [Test]
    internal async Task RoundTripPreservesDirectoriesAndReplaysWithoutOverwrite()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(Path.Combine(root, SourceName, "empty"));
        try
        {
            var source = Path.Combine(root, SourceName);
            await File.WriteAllTextAsync(Path.Combine(source, StoreFile), "memory content");
            var target = Path.Combine(root, TargetValue);
            var snapshot = MemoryTransfer.Capture(source);
            MemoryTransfer.Restore(target, snapshot);
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(target, StoreFile))).IsEqualTo("memory content");
            await Assert.That(Directory.Exists(Path.Combine(target, "empty"))).IsTrue();
            await File.WriteAllTextAsync(Path.Combine(target, StoreFile), "acknowledged successor write");
            MemoryTransfer.Restore(target, snapshot);
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(target, StoreFile))).IsEqualTo("acknowledged successor write");
            await File.WriteAllTextAsync(Path.Combine(source, StoreFile), "different transfer");
            await Assert.That(() => MemoryTransfer.Restore(target, MemoryTransfer.Capture(source))).Throws<IOException>();
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>A destination without a matching durable receipt is never adopted.</summary>
    /// <returns>A task that completes after the assertions.</returns>
    [Test]
    internal async Task RejectsUnverifiedExistingDestination()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(Path.Combine(root, SourceName));
        _ = Directory.CreateDirectory(Path.Combine(root, TargetValue));
        try
        {
            var snapshot = MemoryTransfer.Capture(Path.Combine(root, SourceName));
            await Assert.That(() => MemoryTransfer.Restore(Path.Combine(root, TargetValue), snapshot)).Throws<IOException>();
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>Corruption and oversized input leave no destination behind.</summary>
    /// <returns>A task that completes after the assertions.</returns>
    [Test]
    internal async Task RejectsCorruptionAndOversizedStores()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(root);
        try
        {
            var snapshot = MemoryTransfer.Capture(root);
            snapshot[0] ^= 1;
            var target = Path.Combine(root, TargetValue);
            await Assert.That(() => MemoryTransfer.Restore(target, snapshot)).Throws<InvalidDataException>();
            await Assert.That(Directory.Exists(target)).IsFalse();
            await using (var file = File.Create(Path.Combine(root, "large.db")))
            {
                file.SetLength(MemoryTransfer.MaxSnapshotBytes);
            }

            await Assert.That(() => MemoryTransfer.Capture(root)).Throws<InvalidDataException>();
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
