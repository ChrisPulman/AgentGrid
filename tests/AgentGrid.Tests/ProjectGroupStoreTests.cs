// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks the private project group registry and its validation boundaries.</summary>
internal sealed class ProjectGroupStoreTests
{
    /// <summary>The private registry filename.</summary>
    private const string Registry = "project-groups.json";

    /// <summary>Groups survive restart, update by ID, and can be removed independently.</summary>
    /// <returns>The persistence assertions.</returns>
    [Test]
    internal async Task RoundTripsUpdatesAndRemoves()
    {
        using var folder = new TestFolder();
        var store = new ProjectGroupStore(folder.Path);
        await Assert.That(store.Load()).IsEmpty();
        var first = Group();
        var second = Group() with { Name = "Second", Branch = string.Empty };
        store.Save(first);
        store.Save(second);
        var updated = first with { Name = "Updated", Branch = "feature/shared" };
        store.Save(updated);
        var restored = new ProjectGroupStore(folder.Path);
        var groups = restored.Load();
        const int expectedCount = 2;
        await Assert.That(groups.Length).IsEqualTo(expectedCount);
        await Assert.That(groups[0].Id).IsEqualTo(first.Id);
        await Assert.That(groups[0].Name).IsEqualTo("Updated");
        await Assert.That(groups[0].Branch).IsEqualTo("feature/shared");
        await Assert.That(groups[0].Projects).IsEquivalentTo(first.Projects);
        await Assert.That(groups[1].Id).IsEqualTo(second.Id);
        restored.Remove(first.Id);
        restored.Remove(Guid.NewGuid());
        var remaining = new ProjectGroupStore(folder.Path).Load();
        await Assert.That(remaining.Length).IsEqualTo(1);
        await Assert.That(remaining[0].Id).IsEqualTo(second.Id);
    }

    /// <summary>Invalid group identities, project members and text cannot replace existing data.</summary>
    /// <returns>The validation and preservation assertions.</returns>
    [Test]
    internal async Task RejectsInvalidGroups()
    {
        using var folder = new TestFolder();
        var store = new ProjectGroupStore(folder.Path);
        var valid = Group();
        store.Save(valid);
        await Assert.That(() => store.Save(valid with { Id = Guid.Empty })).Throws<ArgumentException>();
        await Assert.That(() => store.Save(valid with { Name = "  " })).Throws<ArgumentException>();
        const int tooLong = 257;
        await Assert.That(() => store.Save(valid with { Name = new('x', tooLong) })).Throws<ArgumentException>();
        await Assert.That(() => store.Save(valid with { Branch = "--unsafe" })).Throws<ArgumentException>();
        await Assert.That(() => store.Save(valid with { Branch = "bad\nbranch" })).Throws<ArgumentException>();
        await Assert.That(() => store.Save(valid with { Projects = [valid.Projects[0]] })).Throws<ArgumentException>();
        await Assert.That(() => store.Save(valid with { Projects = [valid.Projects[0], valid.Projects[0]] })).Throws<ArgumentException>();
        await Assert.That(() => store.Save(valid with { Projects = [valid.Projects[0], Guid.Empty] })).Throws<ArgumentException>();
        const int tooMany = 33;
        var projects = new Guid[tooMany];
        for (var index = 0; index < projects.Length; index++)
        {
            projects[index] = Guid.NewGuid();
        }

        await Assert.That(() => store.Save(valid with { Projects = projects })).Throws<ArgumentException>();
        await Assert.That(store.Load()[0].Name).IsEqualTo(valid.Name);
    }

    /// <summary>Malformed and unsupported files remain intact and block writes and removals.</summary>
    /// <param name="content">The invalid registry.</param>
    /// <returns>The corruption assertions.</returns>
    [Test]
    [Arguments("{")]
    [Arguments("null")]
    [Arguments("{}")]
    [Arguments("{\"Version\":2,\"Groups\":[]}")]
    [Arguments("{\"Version\":1,\"Groups\":null}")]
    [Arguments("{\"Version\":1,\"Groups\":[],\"Unknown\":true}")]
    [Arguments("{\"Version\":1,\"Version\":1,\"Groups\":[]}")]
    [Arguments("{\"Version\":1,\"Groups\":[null]}")]
    internal async Task CorruptDataIsPreserved(string content)
    {
        using var folder = new TestFolder();
        var store = new ProjectGroupStore(folder.Path);
        var path = Path.Combine(folder.Path, Registry);
        await File.WriteAllTextAsync(path, content);
        await Assert.That(() => store.Load()).Throws<IOException>();
        await Assert.That(() => store.Save(Group())).Throws<IOException>();
        await Assert.That(() => store.Remove(Guid.NewGuid())).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(content);
    }

    /// <summary>Incomplete records and duplicate group identities are rejected on load.</summary>
    /// <returns>The strict record validation assertions.</returns>
    [Test]
    internal async Task RejectsInvalidPersistedRecords()
    {
        using var folder = new TestFolder();
        var store = new ProjectGroupStore(folder.Path);
        var path = Path.Combine(folder.Path, Registry);
        var group = Group();
        var record = $"{{\"Id\":\"{group.Id}\",\"Name\":\"Group\",\"Projects\":[\"{group.Projects[0]}\",\"{group.Projects[1]}\"],\"Branch\":\"main\"}}";
        var duplicate = $"{{\"Version\":1,\"Groups\":[{record},{record}]}}";
        await File.WriteAllTextAsync(path, duplicate);
        await Assert.That(() => store.Load()).Throws<IOException>();
        await Assert.That(() => store.Save(Group())).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(duplicate);
        await File.WriteAllTextAsync(path, $"{{\"Version\":1,\"Groups\":[{{\"Id\":\"{group.Id}\"}}]}}");
        await Assert.That(() => store.Load()).Throws<IOException>();
    }

    /// <summary>Oversized files are refused without modifying their contents.</summary>
    /// <returns>The size and preservation assertions.</returns>
    [Test]
    internal async Task RejectsOversizedFile()
    {
        using var folder = new TestFolder();
        var store = new ProjectGroupStore(folder.Path);
        var path = Path.Combine(folder.Path, Registry);
        const int length = (1024 * 1024) + 1;
        await using (var stream = File.Create(path))
        {
            stream.SetLength(length);
        }

        await Assert.That(() => store.Load()).Throws<IOException>();
        await Assert.That(() => store.Save(Group())).Throws<IOException>();
        await Assert.That(new FileInfo(path).Length).IsEqualTo(length);
    }

    /// <summary>Multiple instances serialize updates, and files are private on Unix.</summary>
    /// <returns>The concurrent update and access assertions.</returns>
    [Test]
    internal async Task ConcurrentInstancesRetainUpdates()
    {
        using var folder = new TestFolder();
        var first = new ProjectGroupStore(folder.Path);
        var second = new ProjectGroupStore(folder.Path);
        var left = Group();
        var right = Group();
        await Task.WhenAll(Task.Run(() => first.Save(left)), Task.Run(() => second.Save(right)));
        var ids = new List<Guid>();
        foreach (var group in first.Load())
        {
            ids.Add(group.Id);
        }

        await Assert.That(ids).IsEquivalentTo([left.Id, right.Id]);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var mode = File.GetUnixFileMode(Path.Combine(folder.Path, Registry));
        await Assert.That(mode & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite)).IsEqualTo(UnixFileMode.None);
    }

    /// <summary>Linked registry files cannot redirect reads or writes.</summary>
    /// <returns>The link refusal assertions.</returns>
    [Test]
    internal async Task RefusesLinkedRegistry()
    {
        using var folder = new TestFolder();
        using var outside = new TestFolder();
        var store = new ProjectGroupStore(folder.Path);
        var target = Path.Combine(outside.Path, "target.json");
        await File.WriteAllTextAsync(target, "retained");
        try
        {
            _ = File.CreateSymbolicLink(Path.Combine(folder.Path, Registry), target);
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
        {
            Skip.When(true, "Creating symbolic links requires Windows developer mode or administrator rights.");
        }

        await Assert.That(() => store.Load()).Throws<IOException>();
        await Assert.That(() => store.Save(Group())).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(target)).IsEqualTo("retained");
    }

    /// <summary>Creates a valid group with independent identities.</summary>
    /// <returns>The test group.</returns>
    private static ProjectGroup Group() => new(Guid.NewGuid(), "Shared", [Guid.NewGuid(), Guid.NewGuid()], "main");
}
