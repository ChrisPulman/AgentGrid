// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.App.Services;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks safe local history lookup and buffer-only formatting.</summary>
internal sealed class WorkspaceToolsTests
{
    /// <summary>Test value for XmlName.</summary>
    private const string XmlName = "project.xml";

    /// <summary>The supported JSON file name.</summary>
    private const string JsonName = "settings.json";

    /// <summary>Checks isolated formatting of an unsaved C# buffer.</summary>
    /// <returns>The asynchronous check.</returns>
    [Test]
    [NotInParallel]
    internal async Task FormatsSourceAsync()
    {
        var result = await WorkspaceFiles.FormatAsync("Program.cs", "class C{\nint x=1;\n}", CancellationToken.None);
        await Assert.That(result).Contains("    int x = 1;");
    }

    /// <summary>A cancelled formatter releases its working directory before its caller cleans up.</summary>
    /// <returns>The cancellation and immediate cleanup assertions.</returns>
    [Test]
    internal async Task CancelledFormatterReleasesItsFolder()
    {
        using var folder = new TestFolder();
        using var cancellation = new CancellationTokenSource();
        var working = Directory.CreateDirectory(Path.Combine(folder.Path, "format")).FullName;
        var started = Path.Combine(working, "started");
        var shell = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe") : "/bin/sh";
        var script = OperatingSystem.IsWindows()
            ? $"[IO.File]::WriteAllText('{started.Replace("'", "''", StringComparison.Ordinal)}', 'ready'); Start-Sleep 120"
            : "printf ready > started; sleep 120";
        string[] arguments = OperatingSystem.IsWindows() ? ["-NoProfile", "-NonInteractive", "-Command", script] : ["-c", script];
        var start = new ProcessStartInfo(shell, arguments) { WorkingDirectory = working, UseShellExecute = false, CreateNoWindow = true };
        var running = WorkspaceFiles.RunFormatterAsync(start, cancellation.Token);
        await Wait.UntilAsync(() => File.Exists(started) || running.IsCompleted);
        if (!File.Exists(started))
        {
            await running;
        }

        await cancellation.CancelAsync();
        await Assert.That(async () => await running).Throws<OperationCanceledException>();
        await WorkspaceFiles.DeleteFormatterFolderAsync(new(working));
        await Assert.That(Directory.Exists(working)).IsFalse();
    }

    /// <summary>JSON formatting preserves number spelling, duplicate properties and escaped string content.</summary>
    /// <returns>The token-preservation and idempotence assertions.</returns>
    [Test]
    internal async Task JsonFormattingChangesOnlyWhitespace()
    {
        const string original = "{\"value\":1.2300e+100,\"value\":-0,\"nested\":[{},[],{\"text\":\"a \\\"b\\\" \\u0041\"}]}\r\n";
        var formatted = WorkspaceFiles.Format(JsonName, original);
        await Assert.That(formatted).Contains("1.2300e+100").And.Contains("-0").And.Contains("\\u0041").And.Contains("a \\\"b\\\"");
        await Assert.That(formatted).Contains("\r\n  \"value\":").And.EndsWith("\r\n");
        await Assert.That(formatted.Replace("\r\n", string.Empty, StringComparison.Ordinal)).DoesNotContain("\n");
        await Assert.That(WorkspaceFiles.Format(JsonName, formatted)).IsEqualTo(formatted);
        await Assert.That(WorkspaceFiles.Format(JsonName, "[]")).IsEqualTo("[]");
    }

    /// <summary>Malformed JSON is reported without repairing or discarding user content.</summary>
    /// <param name="text">The invalid editor buffer.</param>
    /// <returns>The refusal assertion.</returns>
    [Test]
    [Arguments("{broken}")]
    [Arguments("{\"value\": 1,}")]
    [Arguments("{ /* comment */ }")]
    internal async Task RejectsInvalidJson(string text) =>
        await Assert.That(() => WorkspaceFiles.Format(JsonName, text)).Throws<IOException>();

    /// <summary>Formatting retains each established newline convention.</summary>
    /// <param name="newline">The file's newline convention.</param>
    /// <returns>The line-ending assertions.</returns>
    [Test]
    [Arguments("\n")]
    [Arguments("\r\n")]
    [Arguments("\r")]
    internal async Task PreservesFormattingNewlines(string newline)
    {
        var formatted = WorkspaceFiles.Format(JsonName, $"{{\"value\":1}}{newline}");
        await Assert.That(formatted).IsEqualTo($"{{{newline}  \"value\": 1{newline}}}{newline}");
        var xml = WorkspaceFiles.Format(XmlName, $"<Project Sdk='Example'/>{newline}");
        await Assert.That(xml).IsEqualTo($"<Project{newline}  Sdk='Example'/>{newline}");
    }

    /// <summary>Source formats requiring language parsers cannot corrupt raw strings or significant whitespace.</summary>
    /// <param name="name">The unsupported file format.</param>
    /// <returns>The refusal assertion.</returns>
    [Test]
    [Arguments("settings.yaml")]
    [Arguments("README.md")]
    internal async Task RefusesUnsupportedSourceFormatting(string name) =>
        await Assert.That(() => WorkspaceFiles.Format(name, "retain every space  \n")).Throws<IOException>();

    /// <summary>XML formatting leaves significant text, comments, CDATA and escaped values untouched.</summary>
    /// <param name="name">The supported XML-based file.</param>
    /// <returns>The semantic preservation assertions.</returns>
    [Test]
    [Arguments("project.csproj")]
    [Arguments("Directory.Build.props")]
    [Arguments("Directory.Build.targets")]
    [Arguments("document.xml")]
    internal async Task XmlFormattingPreservesCharacterData(string name)
    {
        const string original = "<Project Sdk=\"Example\" Label='a &amp; b'><Text xml:space=\"preserve\">  left <b>bold</b> right  </Text>"
            + "<!-- <fake x='y'/> --><![CDATA[<fake x='y'/>]]></Project>\r\n";
        var formatted = WorkspaceFiles.Format(name, original);
        await Assert.That(formatted).StartsWith("<Project\r\n  Sdk=\"Example\"\r\n  Label='a &amp; b'>");
        await Assert.That(formatted).Contains(">  left <b>bold</b> right  </Text>");
        await Assert.That(formatted).Contains("<!-- <fake x='y'/> -->").And.Contains("<![CDATA[<fake x='y'/>]]>");
        await Assert.That(formatted).EndsWith("\r\n");
        await Assert.That(WorkspaceFiles.Format(name, formatted)).IsEqualTo(formatted);
    }

    /// <summary>XML parsers never resolve DTDs or external entity declarations.</summary>
    /// <returns>The malformed XML and DTD refusal assertions.</returns>
    [Test]
    internal async Task RejectsInvalidOrExternalXml()
    {
        await Assert.That(static () => WorkspaceFiles.Format(XmlName, "<Project>")).Throws<IOException>();
        await Assert.That(static () => WorkspaceFiles.Format(XmlName, "<!DOCTYPE Project SYSTEM 'file:///missing.dtd'><Project />")).Throws<IOException>();
    }

    /// <summary>Formatter input and expanded output stay within the existing file size policy.</summary>
    /// <returns>The bounded-input assertions.</returns>
    [Test]
    internal async Task RejectsOversizedFormatting()
    {
        const int overLimit = (1024 * 1024) + 1;
        await Assert.That(static () => WorkspaceFiles.Format(JsonName, new(' ', overLimit))).Throws<IOException>();
        await Assert.That(static () => WorkspaceFiles.Format(JsonName, "{\"value\":\"binary\0text\"}")).Throws<IOException>();
    }

    /// <summary>History resolves tracked paths containing spaces and never changes the repository.</summary>
    /// <returns>The attribution and read-only assertions.</returns>
    [Test]
    internal async Task BlamesTrackedWorkspaceFile()
    {
        using var repository = await TestRepository.CreateAsync();
        var before = repository.Read(TestRepository.FileName);
        var blame = await WorkspaceFiles.BlameAsync(repository.Root, TestRepository.FileName, CancellationToken.None);
        await Assert.That(blame).Contains("Tester").And.Contains("one").And.Contains("two").And.Contains("three");
        await Assert.That(repository.Read(TestRepository.FileName)).IsEqualTo(before);
        await Assert.That(await repository.GitAsync("status", "--porcelain")).IsEmpty();
    }

    /// <summary>History applies the same path policy and requires an existing tracked file.</summary>
    /// <returns>The rejected-path assertions.</returns>
    [Test]
    internal async Task RejectsUnsafeAndUntrackedHistory()
    {
        using var repository = await TestRepository.CreateAsync();
        const string untracked = "untracked.cs";
        repository.Write(untracked, "not committed");
        await Assert.That(async () => await WorkspaceFiles.BlameAsync(repository.Root, "../outside.txt", CancellationToken.None)).Throws<IOException>();
        await Assert.That(async () => await WorkspaceFiles.BlameAsync(repository.Root, ".git/config", CancellationToken.None)).Throws<IOException>();
        await Assert.That(async () => await WorkspaceFiles.BlameAsync(repository.Root, untracked, CancellationToken.None)).Throws<IOException>();
    }

    /// <summary>The history preview stops at its advertised line and output bounds.</summary>
    /// <returns>The truncation assertions.</returns>
    [Test]
    internal async Task BoundsHistoryOutput()
    {
        using var repository = await TestRepository.CreateAsync();
        const int lines = 205;
        var text = new System.Text.StringBuilder();
        for (var index = 1; index <= lines; index++)
        {
            _ = text.Append("source-line-").Append(index).Append('\n');
        }

        repository.Write(TestRepository.FileName, text.ToString());
        _ = await repository.CommitAsync("Many lines", TestRepository.FileName);
        var blame = await WorkspaceFiles.BlameAsync(repository.Root, TestRepository.FileName, CancellationToken.None);
        await Assert.That(blame).Contains("source-line-200").And.DoesNotContain("source-line-201").And.Contains("Only the first 200 lines");
        const int longLine = 80_000;
        repository.Write(TestRepository.FileName, new('x', longLine));
        _ = await repository.CommitAsync("Long line", TestRepository.FileName);
        var bounded = await WorkspaceFiles.BlameAsync(repository.Root, TestRepository.FileName, CancellationToken.None);
        const int maximumOutput = (64 * 1024) + 100;
        await Assert.That(bounded.Length).IsLessThan(maximumOutput);
        await Assert.That(bounded).Contains("History output truncated");
    }

    /// <summary>Repository-defined text converters cannot run during an attribution lookup.</summary>
    /// <returns>The successful lookup despite an unavailable text converter.</returns>
    [Test]
    internal async Task DoesNotRunGitTextConverters()
    {
        using var repository = await TestRepository.CreateAsync();
        const string attributes = ".gitattributes";
        repository.Write(attributes, "*.txt diff=workspace-test\n");
        _ = await repository.CommitAsync("Text conversion policy", attributes);
        _ = await repository.GitAsync("config", "diff.workspace-test.textconv", "agentgrid-text-converter-that-does-not-exist");
        var blame = await WorkspaceFiles.BlameAsync(repository.Root, TestRepository.FileName, CancellationToken.None);
        await Assert.That(blame).Contains("one").And.Contains("Tester");
    }

    /// <summary>Cancellation stops history work before a process can be started.</summary>
    /// <returns>The cancellation assertion.</returns>
    [Test]
    internal async Task CancelsHistoryLookup()
    {
        using var repository = await TestRepository.CreateAsync();
        using var stopping = new CancellationTokenSource();
        await stopping.CancelAsync();
        await Assert.That(async () => await WorkspaceFiles.BlameAsync(repository.Root, TestRepository.FileName, stopping.Token)).Throws<OperationCanceledException>();
    }
}
