// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks human attribution around successful and refused atomic editor saves.</summary>
internal sealed class OriginEditorTests
{
    /// <summary>The Preserve test value.</summary>
    private const string Preserve = "Preserve";

    /// <summary>The exact edited bytes.</summary>
    private const string Edited = "a human edited this\r\n";

    /// <summary>Both editor save APIs retain exact raw-byte evidence without running Git filters.</summary>
    /// <param name="modern">Whether to use the byte-aware document editor.</param>
    /// <returns>The real repository assertions.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task SuccessfulSaveRecordsHumanEvidence(bool modern)
    {
        using var repo = await TestRepository.CreateAsync();
        await OriginStore.SetEnabledAsync(repo.Root, true, CancellationToken.None);
        try
        {
            repo.Write(".gitattributes", "*.txt filter=origin\n");
            _ = await repo.GitAsync("config", "filter.origin.clean", "echo executed > origin-filter-ran.txt");
            _ = await repo.GitAsync("config", "filter.origin.required", "true");
            var path = Path.Combine(repo.Root, TestRepository.FileName);
            var before = await repo.GitAsync("hash-object", "--no-filters", "--", path);
            var original = await WorkspaceFiles.OpenAsync(repo.Root, TestRepository.FileName, CancellationToken.None);
            await SaveAsync(repo.Root, original, modern);
            var events = await OriginStore.ReadAsync(repo.Root, CancellationToken.None);
            await Assert.That(events).HasSingleItem();
            var capture = events[0];
            await Assert.That(capture.Path).IsEqualTo(TestRepository.FileName);
            await Assert.That(capture.Before).IsEqualTo(before);
            await Assert.That(capture.After).IsEqualTo(await repo.GitAsync("hash-object", "--no-filters", "--", path));
            await Assert.That(capture.Head).IsEqualTo(await repo.GitAsync("rev-parse", "HEAD"));
            await Assert.That(capture.TaskId).IsEqualTo(Guid.Empty);
            await Assert.That(capture.RunId).IsEqualTo(Guid.Empty);
            await Assert.That(capture.Worker).IsEmpty();
            await Assert.That(capture.Conflict).IsFalse();
            await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo(Edited);
            await Assert.That(File.Exists(Path.Combine(repo.Root, "origin-filter-ran.txt"))).IsFalse();
        }
        finally
        {
            await OriginStore.SetEnabledAsync(repo.Root, false, CancellationToken.None);
        }
    }

    /// <summary>Disabled collection does not retain evidence for either editor API.</summary>
    /// <param name="modern">Whether to use the document editor.</param>
    /// <returns>The disabled-store assertions.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task DisabledCollectionSavesWithoutEvidence(bool modern)
    {
        using var repo = await TestRepository.CreateAsync();
        var original = await WorkspaceFiles.OpenAsync(repo.Root, TestRepository.FileName, CancellationToken.None);
        await SaveAsync(repo.Root, original, modern);
        await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo(Edited);
        await Assert.That(await OriginStore.ReadAsync(repo.Root, CancellationToken.None)).IsEmpty();
    }

    /// <summary>Refused writes never attribute another editor's changes to the human.</summary>
    /// <param name="modern">Whether to use the document editor.</param>
    /// <returns>The stale-file and evidence assertions.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task StaleSaveDoesNotRecordEvidence(bool modern)
    {
        using var repo = await TestRepository.CreateAsync();
        await OriginStore.SetEnabledAsync(repo.Root, true, CancellationToken.None);
        try
        {
            var original = await WorkspaceFiles.OpenAsync(repo.Root, TestRepository.FileName, CancellationToken.None);
            repo.Write(TestRepository.FileName, "external write\n");
            await Assert.That(async () => await SaveAsync(repo.Root, original, modern)).Throws<IOException>();
            await Assert.That(await OriginStore.ReadAsync(repo.Root, CancellationToken.None)).IsEmpty();
            await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo("external write\n");
        }
        finally
        {
            await OriginStore.SetEnabledAsync(repo.Root, false, CancellationToken.None);
        }
    }

    /// <summary>Authorization lost after attribution preparation prevents publication of both data and evidence.</summary>
    /// <returns>The refused save assertions.</returns>
    [Test]
    internal async Task RevokedWriteDoesNotRecordEvidence()
    {
        using var repo = await TestRepository.CreateAsync();
        await OriginStore.SetEnabledAsync(repo.Root, true, CancellationToken.None);
        try
        {
            var original = await WorkspaceFiles.OpenAsync(repo.Root, TestRepository.FileName, CancellationToken.None);
            var checks = 0;
            await Assert.That(async () => await WorkspaceFiles.WriteAsync(
                repo.Root,
                TestRepository.FileName,
                original,
                Edited,
                (original.Encoding, Preserve),
                () => Interlocked.Increment(ref checks) == 1,
                CancellationToken.None)).Throws<IOException>();
            await Assert.That(await OriginStore.ReadAsync(repo.Root, CancellationToken.None)).IsEmpty();
            await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo(original.Text);
        }
        finally
        {
            await OriginStore.SetEnabledAsync(repo.Root, false, CancellationToken.None);
        }
    }

    /// <summary>An unchanged editor save does not produce an attribution event.</summary>
    /// <returns>The unchanged-byte assertions.</returns>
    [Test]
    internal async Task UnchangedSaveDoesNotRecordEvidence()
    {
        using var repo = await TestRepository.CreateAsync();
        await OriginStore.SetEnabledAsync(repo.Root, true, CancellationToken.None);
        try
        {
            var original = await WorkspaceFiles.OpenAsync(repo.Root, TestRepository.FileName, CancellationToken.None);
            _ = await WorkspaceFiles.WriteAsync(repo.Root, TestRepository.FileName, original, original.Text, (original.Encoding, Preserve), static () => true, CancellationToken.None);
            await WorkspaceFiles.SaveAsync(repo.Root, TestRepository.FileName, original.Text, original.Text, CancellationToken.None);
            await Assert.That(await OriginStore.ReadAsync(repo.Root, CancellationToken.None)).IsEmpty();
        }
        finally
        {
            await OriginStore.SetEnabledAsync(repo.Root, false, CancellationToken.None);
        }
    }

    /// <summary>Uses the requested editor API with the same reviewed bytes and intended text.</summary>
    /// <param name="root">The selected checkout.</param>
    /// <param name="original">The opened version.</param>
    /// <param name="modern">Whether to use byte-aware saving.</param>
    /// <returns>The save.</returns>
    private static async Task SaveAsync(string root, WorkspaceDocument original, bool modern)
    {
        if (modern)
        {
            _ = await WorkspaceFiles.WriteAsync(root, TestRepository.FileName, original, Edited, (original.Encoding, Preserve), static () => true, CancellationToken.None);
            return;
        }

        await WorkspaceFiles.SaveAsync(root, TestRepository.FileName, original.Text, Edited, CancellationToken.None);
    }
}
