// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.App.Services;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks bounded, read-only preview discovery within the project.</summary>
internal sealed class WorkspaceBinaryTests
{
    /// <summary>Oversized video fixture.</summary>
    private const string Large = "large.mp4";

    /// <summary>Binary file with valid text.</summary>
    private const string Plain = "plain.png";

    /// <summary>Readable content.</summary>
    private const string Greeting = "hello";

    /// <summary>Each supported binary format is discoverable and returned byte-for-byte.</summary>
    /// <param name="extension">The supported extension.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(".pdf")]
    [Arguments(".png")]
    [Arguments(".jpg")]
    [Arguments(".jpeg")]
    [Arguments(".gif")]
    [Arguments(".webp")]
    [Arguments(".mp4")]
    [Arguments(".webm")]
    [Arguments(".mp3")]
    [Arguments(".wav")]
    [Arguments(".ogg")]
    internal async Task PreviewFormatsAreReadAndDiscovered(string extension)
    {
        using var folder = new TestFolder();
        var name = $"asset{extension.ToUpperInvariant()}";
        byte[] content = [0, 1, 2, byte.MaxValue];
        await File.WriteAllBytesAsync(Path.Combine(folder.Path, name), content);
        await Assert.That(WorkspaceFiles.IsBinaryPreview(name)).IsTrue();
        await Assert.That(await WorkspaceFiles.ReadPreviewAsync(folder.Path, name, CancellationToken.None)).IsEquivalentTo(content);
        await Assert.That(await WorkspaceFiles.ListAsync(folder.Path, string.Empty, CancellationToken.None)).Contains(name);
        await Assert.That(await WorkspaceFiles.SearchAsync(folder.Path, name, CancellationToken.None)).Contains(name);
    }

    /// <summary>Oversized assets are discoverable but never allocated as preview data.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OversizedPreviewIsRejected()
    {
        const int previewLimit = 16 * 1_024 * 1_024;
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, Large);
        await using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
        {
            stream.SetLength(previewLimit + 1L);
        }

        await Assert.That(await WorkspaceFiles.SearchAsync(folder.Path, "large", CancellationToken.None)).Contains(Large);
        await Assert.That(async () => await WorkspaceFiles.ReadPreviewAsync(folder.Path, Large, CancellationToken.None)).Throws<IOException>();
    }

    /// <summary>Binary paths never reach text reads or text replacement.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task BinaryAssetCannotBeEditedAsText()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, Plain);
        await File.WriteAllTextAsync(path, Greeting);
        await Assert.That(async () => await WorkspaceFiles.ReadAsync(folder.Path, Plain, CancellationToken.None)).Throws<IOException>();
        await Assert.That(async () => await WorkspaceFiles.OpenAsync(folder.Path, Plain, CancellationToken.None)).Throws<IOException>();
        await Assert.That(async () => await WorkspaceFiles.SaveAsync(folder.Path, Plain, Greeting, "changed", CancellationToken.None)).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(Greeting);
        await Assert.That(async () => await WorkspaceFiles.CreateAsync(folder.Path, "empty.png", directory: false, static () => true, CancellationToken.None)).Throws<IOException>();
    }

    /// <summary>Supported tabular, diagram and Markdown variants remain editable as text.</summary>
    /// <param name="extension">The supported extension.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(".tsv")]
    [Arguments(".mmd")]
    [Arguments(".mermaid")]
    [Arguments(".markdown")]
    [Arguments(".htm")]
    [Arguments(".html")]
    internal async Task TextFormatsRemainEditable(string extension)
    {
        using var folder = new TestFolder();
        var name = $"document{extension}";
        await File.WriteAllTextAsync(Path.Combine(folder.Path, name), "original");
        await WorkspaceFiles.SaveAsync(folder.Path, name, "original", "updated", CancellationToken.None);
        await Assert.That(await WorkspaceFiles.ReadAsync(folder.Path, name, CancellationToken.None)).IsEqualTo("updated");
        await Assert.That(WorkspaceFiles.IsBinaryPreview(name)).IsFalse();
    }

    /// <summary>Unsafe, unsupported and cancelled requests do not read preview data.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InvalidAndCancelledRequestsAreRejected()
    {
        using var folder = new TestFolder();
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "document.txt"), "text");
        await Assert.That(async () => await WorkspaceFiles.ReadPreviewAsync(folder.Path, "document.txt", CancellationToken.None)).Throws<IOException>();
        await Assert.That(async () => await WorkspaceFiles.ReadPreviewAsync(folder.Path, "../private.pdf", CancellationToken.None)).Throws<IOException>();
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        await Assert.That(async () => await WorkspaceFiles.ReadPreviewAsync(folder.Path, "asset.pdf", stop.Token)).Throws<OperationCanceledException>();
    }

    /// <summary>Preview discovery and reads never follow links outside the selected project.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LinkedPreviewIsRejected()
    {
        using var folder = new TestFolder();
        using var outside = new TestFolder();
        await File.WriteAllBytesAsync(Path.Combine(outside.Path, "asset.pdf"), [1]);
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

        await Assert.That(await WorkspaceFiles.SearchAsync(folder.Path, string.Empty, CancellationToken.None)).IsEmpty();
        await Assert.That(async () => await WorkspaceFiles.ReadPreviewAsync(folder.Path, "link/asset.pdf", CancellationToken.None)).Throws<IOException>();
    }
}
