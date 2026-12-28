// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises private attribution storage preferences, atomicity and retention.</summary>
internal sealed class OriginStoreTests
{
    /// <summary>Requires opt-in and clears retained evidence on disable.</summary>
    /// <returns>The preference verification.</returns>
    [Test]
    internal async Task RequiresOptInAndClearsOnDisable()
    {
        using var folder = new TestFolder();
        try
        {
            await Assert.That(await OriginStore.EnabledAsync(folder.Path, CancellationToken.None)).IsFalse();
            await OriginStore.AppendAsync(folder.Path, [Event("ignored")], CancellationToken.None);
            await Assert.That(await OriginStore.ReadAsync(folder.Path, CancellationToken.None)).IsEmpty();
            await OriginStore.SetEnabledAsync(folder.Path, true, CancellationToken.None);
            await OriginStore.AppendAsync(folder.Path, [Event("retained")], CancellationToken.None);
            await Assert.That(await OriginStore.EnabledAsync(folder.Path, CancellationToken.None)).IsTrue();
            await Assert.That(await OriginStore.ReadAsync(folder.Path, CancellationToken.None)).HasSingleItem();
            await OriginStore.SetEnabledAsync(folder.Path, false, CancellationToken.None);
            await OriginStore.SetEnabledAsync(folder.Path, true, CancellationToken.None);
            await Assert.That(await OriginStore.ReadAsync(folder.Path, CancellationToken.None)).IsEmpty();
        }
        finally
        {
            Cleanup(folder.Path);
        }
    }

    /// <summary>Retains every concurrent batch without lost updates.</summary>
    /// <returns>The serialization verification.</returns>
    [Test]
    internal async Task SerializesConcurrentWriters()
    {
        const int count = 24;
        using var folder = new TestFolder();
        try
        {
            await OriginStore.SetEnabledAsync(folder.Path, true, CancellationToken.None);
            List<Task> writes = [];
            for (var index = 0; index < count; index++)
            {
                writes.Add(OriginStore.AppendAsync(folder.Path, [Event($"file-{index}")], CancellationToken.None));
            }

            await Task.WhenAll(writes);
            var events = await OriginStore.ReadAsync(folder.Path, CancellationToken.None);
            HashSet<string> paths = [];
            foreach (var item in events)
            {
                _ = paths.Add(item.Path);
            }

            await Assert.That(events.Length).IsEqualTo(count);
            await Assert.That(paths.Count).IsEqualTo(count);
            await Assert.That(OriginStore.Location(folder.Path).StartsWith(folder.Path, StringComparison.Ordinal)).IsFalse();
        }
        finally
        {
            Cleanup(folder.Path);
        }
    }

    /// <summary>Keeps the latest evidence and treats equivalent checkout paths as one preference.</summary>
    /// <returns>The retention verification.</returns>
    [Test]
    internal async Task BoundsEventsAndCanonicalizesPaths()
    {
        const int extra = 5;
        using var folder = new TestFolder();
        try
        {
            await OriginStore.SetEnabledAsync(folder.Path, true, CancellationToken.None);
            var events = new OriginEvent[OriginStore.MaximumEvents + extra];
            for (var index = 0; index < events.Length; index++)
            {
                events[index] = Event($"file-{index}");
            }

            await OriginStore.AppendAsync(folder.Path, events, CancellationToken.None);
            var retained = await OriginStore.ReadAsync(Path.Combine(folder.Path, "."), CancellationToken.None);
            await Assert.That(retained.Length).IsEqualTo(OriginStore.MaximumEvents);
            await Assert.That(retained[0]).IsEqualTo(events[extra]);
            await Assert.That(retained[^1]).IsEqualTo(events[^1]);
        }
        finally
        {
            Cleanup(folder.Path);
        }
    }

    /// <summary>Refuses an invalid batch in full and can clear a damaged ledger explicitly.</summary>
    /// <returns>The recovery verification.</returns>
    [Test]
    internal async Task RefusesInvalidBatchAndRecoversByDisabling()
    {
        using var folder = new TestFolder();
        try
        {
            await OriginStore.SetEnabledAsync(folder.Path, true, CancellationToken.None);
            var retained = Event("original");
            await OriginStore.AppendAsync(folder.Path, [retained], CancellationToken.None);
            await Assert.That(() => OriginStore.AppendAsync(folder.Path, [Event("new"), Event("../outside")], CancellationToken.None))
                .Throws<InvalidDataException>();
            var events = await OriginStore.ReadAsync(folder.Path, CancellationToken.None);
            await Assert.That(events).HasSingleItem();
            await Assert.That(events[0]).IsEqualTo(retained);
            await File.WriteAllTextAsync(OriginStore.Location(folder.Path), "{broken");
            await Assert.That(() => OriginStore.ReadAsync(folder.Path, CancellationToken.None)).Throws<InvalidDataException>();
            await OriginStore.SetEnabledAsync(folder.Path, false, CancellationToken.None);
            await Assert.That(await OriginStore.EnabledAsync(folder.Path, CancellationToken.None)).IsFalse();
        }
        finally
        {
            Cleanup(folder.Path);
        }
    }

    /// <summary>Creates fingerprint evidence without retaining source contents.</summary>
    /// <param name="path">The observed repository path.</param>
    /// <returns>The observation.</returns>
    private static OriginEvent Event(string path) => new(path, "before", "after", "head", Guid.NewGuid(), Guid.NewGuid(), "worker", false, TimeProvider.System.GetUtcNow());

    /// <summary>Removes isolated owner storage after each temporary checkout test.</summary>
    /// <param name="root">The temporary checkout.</param>
    private static void Cleanup(string root)
    {
        var file = OriginStore.Location(root);
        File.Delete(file);
        File.Delete($"{file}.lock");
    }
}
