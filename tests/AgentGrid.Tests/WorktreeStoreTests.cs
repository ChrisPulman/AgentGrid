// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks private bounded worktree defaults, project overrides and stable checkout identities.</summary>
internal sealed class WorktreeStoreTests
{
    /// <summary>The registry file searched only inside a disposable Master state directory.</summary>
    private const string Registry = "worktrees.json";

    /// <summary>The disposable source directory name.</summary>
    private const string Source = "source";

    /// <summary>The disposable checkout directory name.</summary>
    private const string Checkout = "checkout";

    /// <summary>Defaults and explicit project overrides survive restart and can be removed independently.</summary>
    /// <returns>The options round-trip and inheritance assertions.</returns>
    [Test]
    internal async Task OptionsRoundTripAndOverridesCanBeRemoved()
    {
        using var folder = new TestFolder();
        var root = Path.Combine(folder.Path, Source);
        var other = Path.Combine(folder.Path, "source-other");
        var store = new WorktreeStore(folder.Path);
        await Assert.That(store.DefaultOptions()).IsEqualTo(new());
        await Assert.That(store.ProjectOptions(root)).IsNull();
        var defaults = new WorktreeOptions { BaseRef = "main", RefreshBase = true, Setup = "build\r\nverify", Teardown = "cleanup" };
        var specific = new WorktreeOptions { BaseRef = "feature/source", Scripts = "prepare\nfinish", Copies = "settings.json", Shares = "packages" };
        store.SaveOptions(string.Empty, defaults);
        store.SaveOptions(root, specific);
        var restored = new WorktreeStore(folder.Path);
        await Assert.That(restored.DefaultOptions()).IsEqualTo(defaults);
        await Assert.That(restored.ProjectOptions(root)).IsEqualTo(specific);
        await Assert.That(restored.ProjectOptions(other)).IsNull();
        restored.SaveOptions(root, null);
        await Assert.That(new WorktreeStore(folder.Path).ProjectOptions(root)).IsNull();
        await Assert.That(restored.DefaultOptions()).IsEqualTo(defaults);
        restored.SaveOptions(string.Empty, null);
        await Assert.That(restored.DefaultOptions()).IsEqualTo(new());
    }

    /// <summary>Exact roots remain isolated while lifecycle updates retain a stable checkout ID and creation options.</summary>
    /// <returns>The identity, filtering and lifecycle assertions.</returns>
    [Test]
    internal async Task EntriesRetainIdentityAndExactProjectScope()
    {
        using var folder = new TestFolder();
        var store = new WorktreeStore(folder.Path);
        var root = Path.Combine(folder.Path, Source);
        var first = Entry(folder.Path, root, "first");
        var second = Entry(folder.Path, $"{root}-other", "second");
        store.Save(first);
        store.Save(second);
        var archived = first with { Archived = true };
        store.Save(archived);
        var restored = new WorktreeStore(folder.Path);
        await Assert.That(restored.Entries(root)).IsEquivalentTo([archived]);
        await Assert.That(restored.Entries(second.Root)).IsEquivalentTo([second]);
        await Assert.That(restored.Find(first.Target)).IsEqualTo(archived);
        await Assert.That(restored.Find(second.Target)).IsEqualTo(second);
        await Assert.That(archived.Label).Contains(first.Branch).And.Contains("archived");
        var removed = archived with { Removed = true };
        restored.Save(removed);
        await Assert.That(restored.Entries(root).Length).IsEqualTo(1);
        await Assert.That(restored.Find(first.Target)).IsEqualTo(removed);
        await Assert.That(removed.Label).Contains(first.Branch).And.Contains("removed");
        await Assert.That(first.Label).Contains(first.Branch).And.Contains("active");
    }

    /// <summary>Aliases caused by trailing separators resolve to the same lexical local identity.</summary>
    /// <returns>The normalized lookup assertions.</returns>
    [Test]
    internal async Task NormalizesLocalPathKeys()
    {
        using var folder = new TestFolder();
        var store = new WorktreeStore(folder.Path);
        var root = Path.Combine(folder.Path, Source);
        var entry = Entry(folder.Path, root, Checkout);
        store.Save(entry);
        await Assert.That(store.Entries(root + Path.DirectorySeparatorChar).Length).IsEqualTo(1);
        await Assert.That(store.Find(entry.Target + Path.DirectorySeparatorChar)).IsEqualTo(entry);
        if (OperatingSystem.IsWindows())
        {
            await Assert.That(store.Find(entry.Target.ToUpperInvariant())).IsEqualTo(entry);
        }
    }

    /// <summary>Identity rebinding and duplicate target claims cannot overwrite a retained checkout.</summary>
    /// <returns>The unchanged-registry assertions.</returns>
    [Test]
    internal async Task RejectsIdentityRebindingAndDuplicateTargets()
    {
        using var folder = new TestFolder();
        var store = new WorktreeStore(folder.Path);
        var entry = Entry(folder.Path, Path.Combine(folder.Path, Source), Checkout);
        store.Save(entry);
        await Assert.That(() => store.Save(entry with { Target = Path.Combine(folder.Path, "other") })).Throws<ArgumentException>();
        await Assert.That(() => store.Save(entry with { Root = Path.Combine(folder.Path, "other") })).Throws<ArgumentException>();
        await Assert.That(() => store.Save(entry with { Id = Guid.NewGuid() })).Throws<ArgumentException>();
        await Assert.That(() => store.Save(entry with { Id = Guid.Empty })).Throws<ArgumentException>();
        await Assert.That(() => store.Save(entry with { Target = entry.Root })).Throws<ArgumentException>();
        await Assert.That(store.Entries(entry.Root)).IsEquivalentTo([entry]);
    }

    /// <summary>Corrupt, missing-field, unknown-version and unknown-property files are retained and block all mutations.</summary>
    /// <param name="text">The malformed persisted registry.</param>
    /// <returns>The explicit corruption and preservation assertions.</returns>
    [Test]
    [Arguments("{")]
    [Arguments("null")]
    [Arguments("{}")]
    [Arguments("{\"Version\":99,\"Defaults\":{},\"Projects\":[],\"Entries\":[]}")]
    [Arguments("{\"Version\":1,\"Defaults\":{},\"Projects\":null,\"Entries\":[]}")]
    [Arguments("{\"Version\":1,\"Defaults\":{},\"Projects\":[],\"Entries\":[],\"Unknown\":true}")]
    internal async Task CorruptRegistryIsNeverSilentlyReset(string text)
    {
        using var folder = new TestFolder();
        var store = new WorktreeStore(folder.Path);
        var path = Path.Combine(folder.Path, Registry);
        await File.WriteAllTextAsync(path, text);
        await Assert.That(() => store.DefaultOptions()).Throws<IOException>();
        await Assert.That(() => store.SaveOptions(string.Empty, new())).Throws<IOException>();
        var entry = Entry(folder.Path, Path.Combine(folder.Path, Source), Checkout);
        await Assert.That(() => store.Save(entry)).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(text);
        await Assert.That(Directory.GetFiles(folder.Path, "*.damaged")).IsEmpty();
    }

    /// <summary>Oversized persisted data is rejected before deserialization and is not replaced.</summary>
    /// <returns>The file-size and preservation assertions.</returns>
    [Test]
    internal async Task RejectsOversizedRegistry()
    {
        using var folder = new TestFolder();
        var store = new WorktreeStore(folder.Path);
        var path = Path.Combine(folder.Path, Registry);
        const int tooLarge = (1024 * 1024) + 1;
        await using (var stream = File.Create(path))
        {
            stream.SetLength(tooLarge);
        }

        await Assert.That(() => store.DefaultOptions()).Throws<IOException>();
        await Assert.That(() => store.SaveOptions(string.Empty, new())).Throws<IOException>();
        await Assert.That(new FileInfo(path).Length).IsEqualTo(tooLarge);
    }

    /// <summary>Bounded options reject invalid control characters, malformed references and oversized fields before writing.</summary>
    /// <returns>The input validation and preservation assertions.</returns>
    [Test]
    internal async Task InvalidOptionsCannotReplaceSavedDefaults()
    {
        using var folder = new TestFolder();
        var store = new WorktreeStore(folder.Path);
        var saved = new WorktreeOptions { BaseRef = "main" };
        store.SaveOptions(string.Empty, saved);
        await Assert.That(() => store.SaveOptions(string.Empty, new() { BaseRef = string.Empty })).Throws<ArgumentException>();
        await Assert.That(() => store.SaveOptions(string.Empty, new() { BaseRef = "--upload-pack=other" })).Throws<ArgumentException>();
        await Assert.That(() => store.SaveOptions(string.Empty, new() { BaseRef = "main other" })).Throws<ArgumentException>();
        await Assert.That(() => store.SaveOptions(string.Empty, new() { Setup = "command\0other" })).Throws<ArgumentException>();
        const int tooLong = (16 * 1024) + 1;
        await Assert.That(() => store.SaveOptions(string.Empty, new() { Scripts = new('x', tooLong) })).Throws<ArgumentException>();
        await Assert.That(store.DefaultOptions()).IsEqualTo(saved);
    }

    /// <summary>Relative and traversing project paths never become project registry keys.</summary>
    /// <param name="root">The unsafe project root.</param>
    /// <returns>The rejected-key assertions.</returns>
    [Test]
    [Arguments("relative/project")]
    [Arguments("../project")]
    [Arguments("https://example.com/project")]
    internal async Task RejectsUnsafeProjectRoots(string root)
    {
        using var folder = new TestFolder();
        var store = new WorktreeStore(folder.Path);
        await Assert.That(() => store.SaveOptions(root, new())).Throws<ArgumentException>();
        await Assert.That(() => store.Entries(root)).Throws<ArgumentException>();
        await Assert.That(() => store.Find(root)).Throws<ArgumentException>();
    }

    /// <summary>Local store instances serialize updates instead of losing each other's distinct entries.</summary>
    /// <returns>The retained concurrent-update assertions.</returns>
    [Test]
    internal async Task MultipleInstancesRetainIndependentUpdates()
    {
        using var folder = new TestFolder();
        var first = new WorktreeStore(folder.Path);
        var second = new WorktreeStore(folder.Path);
        var root = Path.Combine(folder.Path, Source);
        var left = Entry(folder.Path, root, "left");
        var right = Entry(folder.Path, root, "right");
        await Task.WhenAll(Task.Run(() => first.Save(left)), Task.Run(() => second.Save(right)));
        await Assert.That(new WorktreeStore(folder.Path).Entries(root)).IsEquivalentTo([left, right]);
    }

    /// <summary>Private writes have owner-only Unix permissions and never place settings in the source checkout.</summary>
    /// <returns>The private storage assertions.</returns>
    [Test]
    internal async Task WritesOnlyInsidePrivateMasterStorage()
    {
        using var folder = new TestFolder();
        using var source = new TestFolder();
        var store = new WorktreeStore(folder.Path);
        store.SaveOptions(source.Path, new() { Setup = "reviewed setup" });
        await Assert.That(File.Exists(Path.Combine(folder.Path, Registry))).IsTrue();
        await Assert.That(Directory.GetFileSystemEntries(source.Path)).IsEmpty();
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var mode = File.GetUnixFileMode(Path.Combine(folder.Path, Registry));
        await Assert.That(mode & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite)).IsEqualTo(UnixFileMode.None);
    }

    /// <summary>A registry path replaced by a symbolic link cannot read or overwrite another file.</summary>
    /// <returns>The linked-file refusal and preservation assertions.</returns>
    [Test]
    internal async Task RejectsLinkedRegistryFiles()
    {
        using var folder = new TestFolder();
        using var outside = new TestFolder();
        var store = new WorktreeStore(folder.Path);
        var external = Path.Combine(outside.Path, "external.json");
        const string retained = "retain this external file";
        await File.WriteAllTextAsync(external, retained);
        try
        {
            _ = File.CreateSymbolicLink(Path.Combine(folder.Path, Registry), external);
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
        {
            Skip.When(true, "Creating symbolic links requires Windows developer mode or administrator rights.");
        }

        await Assert.That(() => store.DefaultOptions()).Throws<IOException>();
        await Assert.That(() => store.SaveOptions(string.Empty, new())).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(external)).IsEqualTo(retained);
    }

    /// <summary>Creates one independent checkout record without requiring its retained paths to still exist.</summary>
    /// <param name="folder">The disposable parent directory.</param>
    /// <param name="root">The exact source root.</param>
    /// <param name="name">The checkout's name.</param>
    /// <returns>The valid stable entry.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static WorktreeEntry Entry(string folder, string root, string name) =>
        new(Guid.NewGuid(), root, Path.Combine(folder, name), $"agentgrid/{name}", new(), false, false);
}
