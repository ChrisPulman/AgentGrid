// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks the private workspace layout and restoration boundary.</summary>
internal sealed class WorkspaceLayoutTests
{
    /// <summary>The isolated project key.</summary>
    private const string ProjectKey = "project";

    /// <summary>Separate projects restore their own tabs, selections and panel geometry.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LayoutsRoundTripPerProject()
    {
        using var folder = new TestFolder();
        var store = new WorkspaceLayoutStore(folder.Path);
        const double height = 400;
        const double ratio = 0.6;
        var layout = new WorkspaceLayout
        {
            Open = true,
            Height = height,
            Ratio = ratio,
            ActiveGroup = 1,
            LeftIndex = 1,
            Left = [new("file", "src/Program.cs", true), new("diff", string.Empty)],
            Right = [new("url", "https://example.com/path"), new("terminal", string.Empty)],
        };
        store.Save("project-one", layout);
        var restored = store.Load("project-one");
        await Assert.That(restored.Open).IsTrue();
        await Assert.That(restored.Height).IsEqualTo(layout.Height);
        await Assert.That(restored.Ratio).IsEqualTo(layout.Ratio);
        await Assert.That(restored.ActiveGroup).IsEqualTo(1);
        await Assert.That(restored.LeftIndex).IsEqualTo(1);
        await Assert.That(restored.Left).IsEquivalentTo(layout.Left);
        await Assert.That(restored.Right).IsEquivalentTo(layout.Right);
        var other = store.Load("project-two");
        await Assert.That(other.Open).IsFalse();
        await Assert.That(other.Left).IsEmpty();
    }

    /// <summary>Rooted, traversing and malformed relative paths cannot be persisted.</summary>
    /// <param name="path">The unsafe path.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("../secret")]
    [Arguments("src/../secret")]
    [Arguments("/absolute")]
    [Arguments("C:\\absolute")]
    [Arguments("\\\\server\\share")]
    [Arguments("src//file")]
    [Arguments("src/./file")]
    [Arguments("src/.. /file")]
    [Arguments("src/parent./file")]
    [Arguments("")]
    internal async Task UnsafeFileTargetsAreRejected(string path)
    {
        using var folder = new TestFolder();
        var store = new WorkspaceLayoutStore(folder.Path);
        var layout = new WorkspaceLayout { Left = [new("file", path)] };
        await Assert.That(() => store.Save(ProjectKey, layout)).Throws<ArgumentException>();
    }

    /// <summary>Only HTTP URLs without credentials, query or fragment may be retained.</summary>
    /// <param name="url">The unsafe address.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("file:///private/data")]
    [Arguments("https://user:password@example.com/")]
    [Arguments("https://@example.com/")]
    [Arguments("https://example.com/?token=secret")]
    [Arguments("https://example.com/#secret")]
    [Arguments("https://example.com/?")]
    [Arguments("https://example.com/#")]
    [Arguments("javascript:alert(1)")]
    [Arguments("relative/path")]
    internal async Task UnsafeWebTargetsAreRejected(string url)
    {
        using var folder = new TestFolder();
        var store = new WorkspaceLayoutStore(folder.Path);
        await Assert.That(() => store.Save(ProjectKey, new() { Left = [new("url", url)] })).Throws<ArgumentException>();
    }

    /// <summary>Invalid indices, geometry and tab kinds are rejected before writing.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InvalidLayoutCannotReplaceSavedState()
    {
        using var folder = new TestFolder();
        var store = new WorkspaceLayoutStore(folder.Path);
        store.Save(ProjectKey, new() { Open = true });
        await Assert.That(() => store.Save(ProjectKey, new() { Height = double.NaN })).Throws<ArgumentException>();
        await Assert.That(() => store.Save(ProjectKey, new() { Ratio = double.PositiveInfinity })).Throws<ArgumentException>();
        await Assert.That(() => store.Save(ProjectKey, new() { ActiveGroup = int.MaxValue })).Throws<ArgumentException>();
        await Assert.That(() => store.Save(ProjectKey, new() { LeftIndex = 1 })).Throws<ArgumentException>();
        await Assert.That(() => store.Save(ProjectKey, new() { Left = [new("terminal", "private")] })).Throws<ArgumentException>();
        await Assert.That(() => store.Save(ProjectKey, new() { Left = [new("unknown", string.Empty)] })).Throws<ArgumentException>();
        await Assert.That(store.Load(ProjectKey).Open).IsTrue();
    }

    /// <summary>Damaged or unsafe persisted files restore to the default closed layout.</summary>
    /// <param name="content">The invalid file content.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("{")]
    [Arguments("null")]
    [Arguments("{\"Open\":true,\"Left\":[{\"Kind\":\"file\",\"Target\":\"../secret\"}]}")]
    [Arguments("{\"Open\":true,\"Height\":999999}")]
    [Arguments("{\"Open\":true,\"Left\":null}")]
    [Arguments("{\"Open\":true,\"Unknown\":true}")]
    internal async Task DamagedLayoutIsNotRestored(string content)
    {
        using var folder = new TestFolder();
        var store = new WorkspaceLayoutStore(folder.Path);
        store.Save(ProjectKey, new() { Open = true });
        var file = Directory.GetFiles(folder.Path, "workspace-*.json")[0];
        await File.WriteAllTextAsync(file, content);
        var layout = store.Load(ProjectKey);
        await Assert.That(layout.Open).IsFalse();
        await Assert.That(layout.Left).IsEmpty();
        await Assert.That(layout.Height).IsEqualTo(new WorkspaceLayout().Height);
    }
}
