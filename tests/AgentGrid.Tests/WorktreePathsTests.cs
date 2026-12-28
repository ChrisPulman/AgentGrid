// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks bounded worktree copies and explicitly authorized shared links.</summary>
internal sealed class WorktreePathsTests
{
    /// <summary>The selected folder.</summary>
    private const string AssetsName = "assets";

    /// <summary>The conflicting target filename.</summary>
    private const string ConflictName = "conflict.txt";

    /// <summary>The ordinary nested parent.</summary>
    private const string NestedName = "nested";

    /// <summary>The unrelated target text.</summary>
    private const string KeepText = "keep";

    /// <summary>The largest accepted copied file.</summary>
    private const long MaximumFileBytes = 16 * 1024 * 1024;

    /// <summary>The ordinary copied fixture.</summary>
    private const string FileName = "sample.txt";

    /// <summary>The original source content.</summary>
    private const string Original = "original Ω\r\n";

    /// <summary>Expected binary contents.</summary>
    private static readonly byte[] _bytes = [0, 1, byte.MaxValue];

    /// <summary>Copies preserve bytes and empty folders while retaining unrelated worktree files.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CopiesFilesAndFoldersWithoutChangingSources()
    {
        using var source = new TestFolder();
        using var target = new TestFolder();
        var nested = Path.Combine(source.Path, AssetsName, "empty");
        _ = Directory.CreateDirectory(nested);
        await File.WriteAllBytesAsync(Path.Combine(source.Path, AssetsName, "binary.dat"), _bytes);
        await File.WriteAllTextAsync(Path.Combine(source.Path, ".gitignore"), "bin/\n");
        await File.WriteAllTextAsync(Path.Combine(target.Path, ".git"), "gitdir: elsewhere");
        await WorktreePaths.ApplyAsync(source.Path, target.Path, "assets\r\n.gitignore", string.Empty, CancellationToken.None);
        await Assert.That(Directory.Exists(Path.Combine(target.Path, AssetsName, "empty"))).IsTrue();
        await Assert.That(await File.ReadAllBytesAsync(Path.Combine(target.Path, AssetsName, "binary.dat"))).IsEquivalentTo(_bytes);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(target.Path, ".gitignore"))).IsEqualTo("bin/\n");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(target.Path, ".git"))).IsEqualTo("gitdir: elsewhere");
        await Assert.That(Directory.Exists(nested)).IsTrue();
    }

    /// <summary>A later conflict prevents all provisioning and preserves existing bytes.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ExistingDestinationPreventsEarlierCopy()
    {
        using var source = new TestFolder();
        using var target = new TestFolder();
        await File.WriteAllTextAsync(Path.Combine(source.Path, FileName), Original);
        await File.WriteAllTextAsync(Path.Combine(source.Path, ConflictName), Original);
        await File.WriteAllTextAsync(Path.Combine(target.Path, ConflictName), KeepText);
        await Assert.That(async () => await WorktreePaths.ApplyAsync(source.Path, target.Path, "sample.txt\nconflict.txt", string.Empty, CancellationToken.None)).Throws<IOException>();
        await Assert.That(File.Exists(Path.Combine(target.Path, FileName))).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(target.Path, ConflictName))).IsEqualTo(KeepText);
    }

    /// <summary>Unsafe relative selections fail before creating any destination.</summary>
    /// <param name="selection">The unsafe path syntax or private filename.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("../outside.txt")]
    [Arguments(".git/config")]
    [Arguments(".env")]
    [Arguments(".env.production")]
    [Arguments(".ssh/id_rsa")]
    [Arguments("credentials.json")]
    [Arguments("private.pem")]
    [Arguments("sample.txt:stream")]
    [Arguments("folder/./sample.txt")]
    [Arguments("folder//sample.txt")]
    internal async Task RejectsUnsafeSelections(string selection)
    {
        using var source = new TestFolder();
        using var target = new TestFolder();
        await Assert.That(async () => await WorktreePaths.ApplyAsync(source.Path, target.Path, selection, string.Empty, CancellationToken.None)).Throws<IOException>();
        await Assert.That(Directory.GetFileSystemEntries(target.Path)).IsEmpty();
    }

    /// <summary>Shared folders receive the same complete private-file inspection as copied folders.</summary>
    /// <param name="shared">Whether to provision a shared folder.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task NestedSecretPreventsAllWrites(bool shared)
    {
        using var source = new TestFolder();
        using var target = new TestFolder();
        _ = Directory.CreateDirectory(Path.Combine(source.Path, AssetsName));
        await File.WriteAllTextAsync(Path.Combine(source.Path, AssetsName, ".env"), "private");
        var copies = shared ? string.Empty : AssetsName;
        var shares = shared ? AssetsName : string.Empty;
        await Assert.That(async () => await WorktreePaths.ApplyAsync(source.Path, target.Path, copies, shares, CancellationToken.None)).Throws<IOException>();
        await Assert.That(Directory.GetFileSystemEntries(target.Path)).IsEmpty();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(source.Path, AssetsName, ".env"))).IsEqualTo("private");
    }

    /// <summary>Cross-list overlaps cannot create ambiguous ownership or shared descendants.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsOverlappingCopyAndShareSelections()
    {
        using var source = new TestFolder();
        using var target = new TestFolder();
        await Assert.That(async () => await WorktreePaths.ApplyAsync(source.Path, target.Path, AssetsName, "assets/item.txt", CancellationToken.None)).Throws<IOException>();
        await Assert.That(Directory.GetFileSystemEntries(target.Path)).IsEmpty();
    }

    /// <summary>A selected source cannot contain the new worktree.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NestedWorktreeCannotBeCopiedIntoItself()
    {
        using var source = new TestFolder();
        var target = Path.Combine(source.Path, "worktrees", "new");
        _ = Directory.CreateDirectory(target);
        await File.WriteAllTextAsync(Path.Combine(source.Path, FileName), Original);
        await WorktreePaths.ApplyAsync(source.Path, target, FileName, string.Empty, CancellationToken.None);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(target, FileName))).IsEqualTo(Original);
        await Assert.That(async () => await WorktreePaths.ApplyAsync(source.Path, target, "worktrees", string.Empty, CancellationToken.None)).Throws<IOException>();
    }

    /// <summary>Oversized sparse files are rejected during preflight.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OversizedSourceLeavesTargetEmpty()
    {
        using var source = new TestFolder();
        using var target = new TestFolder();
        await using (var stream = File.Create(Path.Combine(source.Path, FileName)))
        {
            stream.SetLength(MaximumFileBytes + 1);
        }

        await Assert.That(async () => await WorktreePaths.ApplyAsync(source.Path, target.Path, FileName, string.Empty, CancellationToken.None)).Throws<IOException>();
        await Assert.That(Directory.GetFileSystemEntries(target.Path)).IsEmpty();
    }

    /// <summary>Explicit shares create actual links or report denied platform permission without making a copy.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SharedFileIsAnExplicitLinkOrPermissionWarning()
    {
        using var source = new TestFolder();
        using var target = new TestFolder();
        await File.WriteAllTextAsync(Path.Combine(source.Path, FileName), Original);
        var destination = Path.Combine(target.Path, FileName);
        try
        {
            await WorktreePaths.ApplyAsync(source.Path, target.Path, string.Empty, FileName, CancellationToken.None);
        }
        catch (IOException exception)
        {
            await Assert.That(exception.Message).Contains("symbolic-link permission");
            await Assert.That(File.Exists(destination)).IsFalse();
            return;
        }

        try
        {
            await Assert.That(new FileInfo(destination).LinkTarget).IsNotNull();
            await Assert.That(await File.ReadAllTextAsync(destination)).IsEqualTo(Original);
            await File.WriteAllTextAsync(destination, "shared update");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(source.Path, FileName))).IsEqualTo("shared update");
        }
        finally
        {
            File.Delete(destination);
        }
    }

    /// <summary>Shared directories link the selected folder and cannot subsequently become copy sources.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SharedFolderRemainsLinkedAndCannotBeRecopied()
    {
        using var source = new TestFolder();
        using var target = new TestFolder();
        using var other = new TestFolder();
        _ = Directory.CreateDirectory(Path.Combine(source.Path, AssetsName));
        await File.WriteAllTextAsync(Path.Combine(source.Path, AssetsName, FileName), Original);
        var destination = Path.Combine(target.Path, AssetsName);
        try
        {
            await WorktreePaths.ApplyAsync(source.Path, target.Path, string.Empty, AssetsName, CancellationToken.None);
        }
        catch (IOException exception)
        {
            await Assert.That(exception.Message).Contains("symbolic-link permission");
            await Assert.That(Directory.Exists(destination)).IsFalse();
            return;
        }

        try
        {
            await Assert.That(new DirectoryInfo(destination).LinkTarget).IsNotNull();
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(destination, FileName))).IsEqualTo(Original);
            await Assert.That(async () => await WorktreePaths.ApplyAsync(target.Path, other.Path, AssetsName, string.Empty, CancellationToken.None)).Throws<IOException>();
            await Assert.That(async () => await WorktreePaths.ApplyAsync(target.Path, other.Path, "assets/sample.txt", string.Empty, CancellationToken.None)).Throws<IOException>();
            await Assert.That(Directory.GetFileSystemEntries(other.Path)).IsEmpty();
        }
        finally
        {
            Directory.Delete(destination, recursive: false);
        }

        await Assert.That(await File.ReadAllTextAsync(Path.Combine(source.Path, AssetsName, FileName))).IsEqualTo(Original);
    }

    /// <summary>Existing ordinary parents permit copying a deeply selected file.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NestedCopyReusesExistingParents()
    {
        using var source = new TestFolder();
        using var target = new TestFolder();
        _ = Directory.CreateDirectory(Path.Combine(source.Path, AssetsName, NestedName));
        _ = Directory.CreateDirectory(Path.Combine(target.Path, AssetsName));
        await File.WriteAllTextAsync(Path.Combine(source.Path, AssetsName, NestedName, FileName), Original);
        await File.WriteAllTextAsync(Path.Combine(target.Path, AssetsName, "keep.txt"), KeepText);
        await WorktreePaths.ApplyAsync(source.Path, target.Path, "assets/nested/sample.txt", string.Empty, CancellationToken.None);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(target.Path, AssetsName, NestedName, FileName))).IsEqualTo(Original);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(target.Path, AssetsName, "keep.txt"))).IsEqualTo(KeepText);
    }

    /// <summary>Combined copy budgets are checked before transferring any source bytes.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AggregateCopyBoundPreventsPartialResults()
    {
        using var source = new TestFolder();
        using var target = new TestFolder();
        _ = Directory.CreateDirectory(Path.Combine(source.Path, AssetsName));
        const int files = 5;
        for (var index = 0; index < files; index++)
        {
            await using var stream = File.Create(Path.Combine(source.Path, AssetsName, $"{index}.dat"));
            stream.SetLength(MaximumFileBytes);
        }

        await Assert.That(async () => await WorktreePaths.ApplyAsync(source.Path, target.Path, AssetsName, string.Empty, CancellationToken.None)).Throws<IOException>();
        await Assert.That(Directory.GetFileSystemEntries(target.Path)).IsEmpty();
    }

    /// <summary>Cancellation before validation creates no filesystem entries.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CancellationLeavesTargetEmpty()
    {
        using var source = new TestFolder();
        using var target = new TestFolder();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.That(async () => await WorktreePaths.ApplyAsync(source.Path, target.Path, FileName, string.Empty, cancellation.Token)).Throws<OperationCanceledException>();
        await Assert.That(Directory.GetFileSystemEntries(target.Path)).IsEmpty();
    }
}
