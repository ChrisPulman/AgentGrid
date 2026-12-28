// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.App.Services;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks bounded workspace listing and authorized file mutations.</summary>
internal sealed class WorkspaceExplorerTests
{
    /// <summary>Test value for NewFile.</summary>
    private const string NewFile = "new.cs";

    /// <summary>Test value for Greeting.</summary>
    private const string Greeting = "hello";

    /// <summary>Test value for Renamed.</summary>
    private const string Renamed = "renamed";

    /// <summary>Test value for OriginalFile.</summary>
    private const string OriginalFile = "original.cs";

    /// <summary>Lists only editable direct children and marks directories with a slash.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ListingReturnsSafeRelativeEntries()
    {
        using var folder = new TestFolder();
        _ = Directory.CreateDirectory(Path.Combine(folder.Path, "src"));
        _ = Directory.CreateDirectory(Path.Combine(folder.Path, ".git"));
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "code.cs"), "code");
        await File.WriteAllTextAsync(Path.Combine(folder.Path, ".env"), "secret");
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "image.png"), "image");
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "src", "inside.cs"), "inside");
        var root = await WorkspaceFiles.ListAsync(folder.Path, string.Empty, CancellationToken.None);
        await Assert.That(root).IsEquivalentTo(["code.cs", "image.png", "src/"]);
        var child = await WorkspaceFiles.ListAsync(folder.Path, "src", CancellationToken.None);
        await Assert.That(child).IsEquivalentTo(["src/inside.cs"]);
        await Assert.That(async () => await WorkspaceFiles.ListAsync(folder.Path, "../", CancellationToken.None)).Throws<IOException>();
    }

    /// <summary>Creates and moves both files and folders without replacing existing entries.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CreateAndMoveKeepExistingContents()
    {
        using var folder = new TestFolder();
        await WorkspaceFiles.CreateAsync(folder.Path, "src", directory: true, static () => true, CancellationToken.None);
        await WorkspaceFiles.CreateAsync(folder.Path, "src/new.cs", directory: false, static () => true, CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "src", NewFile), Greeting);
        await WorkspaceFiles.MoveAsync(folder.Path, "src/new.cs", "src/renamed.cs", static () => true, CancellationToken.None);
        await WorkspaceFiles.MoveAsync(folder.Path, "src", Renamed, static () => true, CancellationToken.None);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(folder.Path, Renamed, "renamed.cs"))).IsEqualTo(Greeting);
        await WorkspaceFiles.CreateAsync(folder.Path, "existing.cs", directory: false, static () => true, CancellationToken.None);
        await Assert.That(async () => await WorkspaceFiles.MoveAsync(folder.Path, "renamed/renamed.cs", "existing.cs", static () => true, CancellationToken.None)).Throws<IOException>();
        await Assert.That(File.Exists(Path.Combine(folder.Path, Renamed, "renamed.cs"))).IsTrue();
    }

    /// <summary>Refused and withdrawn permission cause no filesystem changes.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RevokedPermissionPreventsMutation()
    {
        using var folder = new TestFolder();
        var checks = 0;
        bool Withdraw()
        {
            checks++;
            return checks == 1;
        }
        await Assert.That(async () => await WorkspaceFiles.CreateAsync(folder.Path, NewFile, directory: false, Withdraw, CancellationToken.None)).Throws<IOException>();
        await Assert.That(File.Exists(Path.Combine(folder.Path, NewFile))).IsFalse();
        await File.WriteAllTextAsync(Path.Combine(folder.Path, OriginalFile), Greeting);
        await Assert.That(async () => await WorkspaceFiles.MoveAsync(folder.Path, OriginalFile, NewFile, static () => false, CancellationToken.None)).Throws<IOException>();
        await Assert.That(File.Exists(Path.Combine(folder.Path, OriginalFile))).IsTrue();
    }

    /// <summary>Unsafe paths and a directory moved inside itself are rejected.</summary>
    /// <param name="path">The disallowed target.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("../outside.cs")]
    [Arguments("src/../outside.cs")]
    [Arguments("src/")]
    [Arguments("C:\\outside.cs")]
    [Arguments(".env")]
    internal async Task InvalidTargetsCannotBeCreated(string path)
    {
        using var folder = new TestFolder();
        _ = Directory.CreateDirectory(Path.Combine(folder.Path, "src"));
        await Assert.That(async () => await WorkspaceFiles.CreateAsync(folder.Path, path, directory: false, static () => true, CancellationToken.None)).Throws<IOException>();
        await Assert.That(async () => await WorkspaceFiles.MoveAsync(folder.Path, "src", "src/nested", static () => true, CancellationToken.None)).Throws<IOException>();
    }

    /// <summary>Read-only entries and their containing moves preserve existing files.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReadOnlyContentCannotBeMoved()
    {
        using var folder = new TestFolder();
        var source = Directory.CreateDirectory(Path.Combine(folder.Path, "src"));
        var file = Path.Combine(source.FullName, "readonly.cs");
        await File.WriteAllTextAsync(file, Greeting);
        File.SetAttributes(file, File.GetAttributes(file) | FileAttributes.ReadOnly);
        try
        {
            await Assert.That(async () => await WorkspaceFiles.MoveAsync(folder.Path, "src", "target", static () => true, CancellationToken.None)).Throws<IOException>();
            await Assert.That(File.Exists(file)).IsTrue();
        }
        finally
        {
            File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
        }
    }

    /// <summary>Linked directories cannot be listed or used as mutation parents.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LinksCannotEscapeTheProject()
    {
        using var folder = new TestFolder();
        using var outside = new TestFolder();
        var link = Path.Combine(folder.Path, "link");
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in new[] { "/d", "/c", "mklink", "/J", link, outside.Path })
            {
                start.ArgumentList.Add(argument);
            }

            var result = await ToolProcess.RunAsync(start, CancellationToken.None);
            await Assert.That(result.Code).IsEqualTo(0);
        }
        else
        {
            _ = Directory.CreateSymbolicLink(link, outside.Path);
        }

        await Assert.That(await WorkspaceFiles.ListAsync(folder.Path, string.Empty, CancellationToken.None)).IsEmpty();
        await Assert.That(async () => await WorkspaceFiles.ListAsync(folder.Path, "link", CancellationToken.None)).Throws<IOException>();
        await Assert.That(async () => await WorkspaceFiles.CreateAsync(folder.Path, "link/escape.cs", directory: false, static () => true, CancellationToken.None)).Throws<IOException>();
        await Assert.That(File.Exists(Path.Combine(outside.Path, "escape.cs"))).IsFalse();
    }
}
