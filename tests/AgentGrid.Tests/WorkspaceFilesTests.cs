// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.App.Services;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks scoped local text editing, path discovery and conflict-aware replacement.</summary>
internal sealed class WorkspaceFilesTests
{
    /// <summary>The editor’s temporary sibling pattern.</summary>
    private const string ScratchPattern = ".agentgrid-edit-*.tmp";

    /// <summary>The ordinary source file.</summary>
    private const string SourceName = "Program.cs";

    /// <summary>The reviewed source text.</summary>
    private const string Original = "original\r\n";

    /// <summary>The edited source text.</summary>
    private const string Edited = "edited\r\n";

    /// <summary>The hidden secret fixture.</summary>
    private const string EnvironmentName = ".env";

    /// <summary>The safe ignore-file fixture.</summary>
    private const string IgnoreName = ".gitignore";

    /// <summary>The case-sensitive credentials fixture.</summary>
    private const string CredentialsName = "credentials.json";

    /// <summary>Path discovery includes safe dotfiles and never decodes file contents.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SearchMatchesPathsWithoutReadingContents()
    {
        using var folder = new TestFolder();
        await File.WriteAllTextAsync(Path.Combine(folder.Path, SourceName), "name is unrelated to the query");
        await File.WriteAllTextAsync(Path.Combine(folder.Path, IgnoreName), "bin/\nobj/\n");
        await File.WriteAllBytesAsync(Path.Combine(folder.Path, "invalid.txt"), [byte.MaxValue]);
        await File.WriteAllTextAsync(Path.Combine(folder.Path, EnvironmentName), "secret");
        await File.WriteAllTextAsync(Path.Combine(folder.Path, CredentialsName), "secret");
        var matches = await WorkspaceFiles.SearchAsync(folder.Path, "program", CancellationToken.None);
        await Assert.That(matches).IsEquivalentTo([SourceName]);
        var all = await WorkspaceFiles.SearchAsync(folder.Path, string.Empty, CancellationToken.None);
        await Assert.That(all).Contains(IgnoreName);
        await Assert.That(all).Contains("invalid.txt");
        await Assert.That(all).DoesNotContain(EnvironmentName);
        await Assert.That(all).DoesNotContain(CredentialsName);
    }

    /// <summary>Safe nested workflow files and common source dotfiles remain editable.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SafeDotfilesAndWorkflowPathsRemainEditable()
    {
        using var folder = new TestFolder();
        await File.WriteAllTextAsync(Path.Combine(folder.Path, IgnoreName), Original);
        var workflow = Path.Combine(folder.Path, ".github", "workflows");
        _ = Directory.CreateDirectory(workflow);
        await File.WriteAllTextAsync(Path.Combine(workflow, "ci.yml"), Original);
        await Assert.That(await WorkspaceFiles.ReadAsync(folder.Path, IgnoreName, CancellationToken.None)).IsEqualTo(Original);
        await WorkspaceFiles.SaveAsync(folder.Path, IgnoreName, Original, Edited, CancellationToken.None);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(folder.Path, IgnoreName))).IsEqualTo(Edited);
        var matches = await WorkspaceFiles.SearchAsync(folder.Path, "workflow", CancellationToken.None);
        await Assert.That(matches).IsEquivalentTo([".github/workflows/ci.yml"]);
    }

    /// <summary>Existing BOM choice and line endings survive a complete replacement.</summary>
    /// <param name="preamble">Whether the existing file contains a UTF-8 preamble.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task SavePreservesExistingPreamble(bool preamble)
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        var encoding = new UTF8Encoding(preamble, true);
        await File.WriteAllTextAsync(path, Original, encoding);
        var opened = await WorkspaceFiles.ReadAsync(folder.Path, SourceName, CancellationToken.None);
        await Assert.That(opened).IsEqualTo(Original);
        await WorkspaceFiles.SaveAsync(folder.Path, SourceName, opened, Edited, CancellationToken.None);
        var bytes = await File.ReadAllBytesAsync(path);
        var marker = Encoding.UTF8.GetPreamble();
        await Assert.That(bytes.AsSpan().StartsWith(marker)).IsEqualTo(preamble);
        await Assert.That(await WorkspaceFiles.ReadAsync(folder.Path, SourceName, CancellationToken.None)).IsEqualTo(Edited);
        await Assert.That(Directory.GetFiles(folder.Path, ScratchPattern)).IsEmpty();
    }

    /// <summary>Directory write access cannot override the read-only attribute.</summary>
    /// <returns>The save checks.</returns>
    [Test]
    internal async Task ReadOnlyFileCannotBeReplaced()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        await File.WriteAllTextAsync(path, Original);
        var attributes = File.GetAttributes(path);
        File.SetAttributes(path, attributes | FileAttributes.ReadOnly);
        try
        {
            await Assert.That(WorkspaceFiles.CanWrite(folder.Path, SourceName)).IsFalse();
            await Assert.That(async () => await WorkspaceFiles.SaveAsync(folder.Path, SourceName, Original, Edited, CancellationToken.None)).Throws<IOException>();
            await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(Original);
        }
        finally
        {
            File.SetAttributes(path, attributes);
        }
    }

    /// <summary>Rechecks the active host policy immediately before committing a prepared edit.</summary>
    /// <returns>The save checks.</returns>
    [Test]
    internal async Task RevocationPreventsReplacement()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        await File.WriteAllTextAsync(path, Original);
        var allowed = true;
        bool Check()
        {
            var result = allowed;
            allowed = false;
            return result;
        }

        await Assert.That(async () => await WorkspaceFiles.SaveAsync(folder.Path, SourceName, Original, Edited, CancellationToken.None, Check)).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(Original);
        await Assert.That(Directory.GetFiles(folder.Path, ScratchPattern)).IsEmpty();
    }

    /// <summary>An external change is retained while the unsaved editor text remains available to its caller.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SaveRejectsAChangedOriginal()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        await File.WriteAllTextAsync(path, Original);
        var opened = await WorkspaceFiles.ReadAsync(folder.Path, SourceName, CancellationToken.None);
        const string external = "external edit";
        await File.WriteAllTextAsync(path, external);
        await Assert.That(async () => await WorkspaceFiles.SaveAsync(folder.Path, SourceName, opened, Edited, CancellationToken.None)).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(external);
    }

    /// <summary>Two editor panes cannot both replace the same reviewed version.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ConcurrentSavesKeepOneCompleteVersion()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        await File.WriteAllTextAsync(path, Original);
        var first = CaptureSaveAsync(folder.Path, "first pane");
        var second = CaptureSaveAsync(folder.Path, "second pane");
        var outcomes = await Task.WhenAll(first, second);
        await Assert.That(outcomes[0] != outcomes[1]).IsTrue();
        var content = await File.ReadAllTextAsync(path);
        await Assert.That(content is "first pane" or "second pane").IsTrue();
        await Assert.That(Directory.GetFiles(folder.Path, ScratchPattern)).IsEmpty();
    }

    /// <summary>Traversal, secret names and repository metadata never become editable paths.</summary>
    /// <param name="relative">The rejected relative path.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("../outside.txt")]
    [Arguments("..\\outside.txt")]
    [Arguments(".env")]
    [Arguments(".env.local")]
    [Arguments("credentials.json")]
    [Arguments(".ssh/config.txt")]
    [Arguments(".git/config.txt")]
    [Arguments("file.txt:stream")]
    [Arguments("./Program.cs")]
    internal async Task RejectsUnsafeRelativePaths(string relative)
    {
        using var folder = new TestFolder();
        await Assert.That(async () => await WorkspaceFiles.ReadAsync(folder.Path, relative, CancellationToken.None)).Throws<IOException>();
        await Assert.That(async () => await WorkspaceFiles.SaveAsync(folder.Path, relative, Original, Edited, CancellationToken.None)).Throws<IOException>();
    }

    /// <summary>Missing files are never created by the save operation.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MissingFilesAreNotCreated()
    {
        using var folder = new TestFolder();
        await Assert.That(async () => await WorkspaceFiles.ReadAsync(folder.Path, SourceName, CancellationToken.None)).Throws<IOException>();
        await Assert.That(async () => await WorkspaceFiles.SaveAsync(folder.Path, SourceName, Original, Edited, CancellationToken.None)).Throws<IOException>();
        await Assert.That(File.Exists(Path.Combine(folder.Path, SourceName))).IsFalse();
    }

    /// <summary>Invalid UTF-8 and binary data cannot be silently rewritten.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsBinaryAndMalformedUtf8()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        await File.WriteAllBytesAsync(path, [byte.MaxValue]);
        await Assert.That(async () => await WorkspaceFiles.ReadAsync(folder.Path, SourceName, CancellationToken.None)).Throws<IOException>();
        await File.WriteAllBytesAsync(path, [0]);
        await Assert.That(async () => await WorkspaceFiles.ReadAsync(folder.Path, SourceName, CancellationToken.None)).Throws<IOException>();
        await File.WriteAllTextAsync(path, Original);
        await Assert.That(async () => await WorkspaceFiles.SaveAsync(folder.Path, SourceName, Original, "binary\0text", CancellationToken.None)).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(Original);
    }

    /// <summary>Oversized reads and replacements remain bounded.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsOversizedFilesAndEdits()
    {
        const int OverLimitBytes = (1024 * 1024) + 1;
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        await using (var file = File.Create(path))
        {
            file.SetLength(OverLimitBytes);
        }

        await Assert.That(async () => await WorkspaceFiles.ReadAsync(folder.Path, SourceName, CancellationToken.None)).Throws<IOException>();
        await File.WriteAllTextAsync(path, Original);
        await Assert.That(async () => await WorkspaceFiles.SaveAsync(folder.Path, SourceName, Original, new('x', OverLimitBytes), CancellationToken.None)).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(Original);
    }

    /// <summary>Search returns only its documented number of relative paths.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SearchCapsResults()
    {
        const int CreatedFiles = 205;
        const int MaximumMatches = 200;
        using var folder = new TestFolder();
        for (var index = 0; index < CreatedFiles; index++)
        {
            await File.WriteAllTextAsync(Path.Combine(folder.Path, $"source-{index}.cs"), Original);
        }

        var files = await WorkspaceFiles.SearchAsync(folder.Path, string.Empty, CancellationToken.None);
        await Assert.That(files.Length).IsEqualTo(MaximumMatches);
        await Assert.That(Array.TrueForAll(files, static file => !Path.IsPathRooted(file))).IsTrue();
    }

    /// <summary>Cancellation prevents a prepared edit from becoming a new file version.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CancelledOperationsLeaveTheExistingFile()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        await File.WriteAllTextAsync(path, Original);
        using var stopping = new CancellationTokenSource();
        await stopping.CancelAsync();
        await Assert.That(async () => await WorkspaceFiles.SearchAsync(folder.Path, string.Empty, stopping.Token)).Throws<OperationCanceledException>();
        await Assert.That(async () => await WorkspaceFiles.ReadAsync(folder.Path, SourceName, stopping.Token)).Throws<OperationCanceledException>();
        await Assert.That(async () => await WorkspaceFiles.SaveAsync(folder.Path, SourceName, Original, Edited, stopping.Token)).Throws<OperationCanceledException>();
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(Original);
    }

    /// <summary>Directory links are absent from discovery and rejected by explicit reads and saves.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsLinkedWorkspacePaths()
    {
        using var folder = new TestFolder();
        using var outside = new TestFolder();
        var path = Path.Combine(outside.Path, SourceName);
        await File.WriteAllTextAsync(path, Original);
        var linked = Path.Combine(folder.Path, "linked");
        try
        {
            _ = Directory.CreateSymbolicLink(linked, outside.Path);
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
        {
            Skip.When(true, "Creating symbolic links requires Windows developer mode or administrator rights.");
        }

        const string relative = $"linked/{SourceName}";
        await Assert.That(await WorkspaceFiles.SearchAsync(folder.Path, string.Empty, CancellationToken.None)).IsEmpty();
        await Assert.That(async () => await WorkspaceFiles.ReadAsync(folder.Path, relative, CancellationToken.None)).Throws<IOException>();
        await Assert.That(async () => await WorkspaceFiles.SaveAsync(folder.Path, relative, Original, Edited, CancellationToken.None)).Throws<IOException>();
        await Assert.That(async () => await WorkspaceFiles.SearchAsync(linked, string.Empty, CancellationToken.None)).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(Original);
    }

    /// <summary>Captures a competing save's ordinary conflict without suppressing other failures.</summary>
    /// <param name="root">The selected project.</param>
    /// <param name="text">The pane's edit.</param>
    /// <returns>Whether that pane's complete edit was saved.</returns>
    private static async Task<bool> CaptureSaveAsync(string root, string text)
    {
        try
        {
            await WorkspaceFiles.SaveAsync(root, SourceName, Original, text, CancellationToken.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
