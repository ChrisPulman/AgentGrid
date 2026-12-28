// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using AgentGrid.App.Services;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks explicit approval and bounded local worktree script execution.</summary>
internal sealed class WorktreeScriptTests
{
    /// <summary>A reviewed script executes in the selected worktree and returns its output.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ApprovedScriptRunsInWorktree()
    {
        using var folder = new TestFolder();
        var script = OperatingSystem.IsWindows() ? "Write-Output 'approved'; (Get-Location).Path" : "printf 'approved\\n'; pwd";
        var output = await WorktreeScript.RunAsync(folder.Path, script, approved: true, CancellationToken.None);
        await Assert.That(output).Contains("approved");
        await Assert.That(output).Contains(Path.GetFileName(folder.Path));
        await Assert.That(WorktreeScript.Shell).IsEqualTo(OperatingSystem.IsWindows() ? "Windows PowerShell" : "/bin/sh");
    }

    /// <summary>Missing approval never runs the supplied script.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MissingApprovalDoesNotRunScript()
    {
        using var folder = new TestFolder();
        var script = OperatingSystem.IsWindows() ? "Set-Content marker.txt 'unexpected'" : "printf unexpected > marker.txt";
        await Assert.That(async () => await WorktreeScript.RunAsync(folder.Path, script, approved: false, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(File.Exists(Path.Combine(folder.Path, "marker.txt"))).IsFalse();
    }

    /// <summary>Unapproved files in the worktree are never automatically loaded.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RunsOnlyTheSuppliedText()
    {
        using var folder = new TestFolder();
        var fileName = OperatingSystem.IsWindows() ? "setup.ps1" : "setup.sh";
        var script = OperatingSystem.IsWindows() ? "Set-Content marker.txt 'unexpected'" : "printf unexpected > marker.txt";
        await File.WriteAllTextAsync(Path.Combine(folder.Path, fileName), script);
        var supplied = OperatingSystem.IsWindows() ? "Write-Output 'reviewed'" : "printf reviewed";
        var output = await WorktreeScript.RunAsync(folder.Path, supplied, approved: true, CancellationToken.None);
        await Assert.That(output).Contains("reviewed");
        await Assert.That(File.Exists(Path.Combine(folder.Path, "marker.txt"))).IsFalse();
    }

    /// <summary>A nonzero exit is reported with its exit code and bounded error output.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NonzeroExitIsReported()
    {
        using var folder = new TestFolder();
        var script = OperatingSystem.IsWindows() ? "[Console]::Error.WriteLine('failed'); exit 7" : "printf failed >&2; exit 7";
        var failure = await Assert.That(async () => await WorktreeScript.RunAsync(folder.Path, script, approved: true, CancellationToken.None)).Throws<IOException>();
        await Assert.That(failure!.Message).Contains("code 7").And.Contains("failed");
    }

    /// <summary>Large output is drained without retaining it all in memory.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OutputIsBounded()
    {
        using var folder = new TestFolder();
        const int outputLength = 70_000;
        var script = OperatingSystem.IsWindows() ? "Write-Output ('x' * 70000)" : "printf '%070000d' 0";
        var output = await WorktreeScript.RunAsync(folder.Path, script, approved: true, CancellationToken.None);
        await Assert.That(output).Contains("[Output truncated]");
        await Assert.That(output.Length).IsLessThan(outputLength);
    }

    /// <summary>A cancelled request waits for its shell and Windows child to exit.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CancellationStopsTheScript()
    {
        using var folder = new TestFolder();
        using var cancellation = new CancellationTokenSource();
        var started = Path.Combine(folder.Path, "started");
        var temporary = Path.Combine(folder.Path, "started.tmp");
        var script = OperatingSystem.IsWindows()
            ? "$child = Start-Process -WindowStyle Hidden -FilePath \"$PSHOME\\powershell.exe\" "
                + "-ArgumentList '-NoProfile', '-NonInteractive', '-Command', 'Start-Sleep 120' -PassThru; "
                + $"[IO.File]::WriteAllText('{temporary.Replace("'", "''", StringComparison.Ordinal)}', \"$PID,$($child.Id)\"); "
                + $"Move-Item -LiteralPath '{temporary.Replace("'", "''", StringComparison.Ordinal)}' '{started.Replace("'", "''", StringComparison.Ordinal)}'; Start-Sleep 120"
            : "printf '%s' \"$$\" > started.tmp; mv started.tmp started; sleep 30";
        var running = WorktreeScript.RunAsync(folder.Path, script, approved: true, cancellation.Token);
        await Wait.UntilAsync(() => File.Exists(started) || running.IsCompleted);
        if (!File.Exists(started))
        {
            _ = await running;
        }

        var identifiers = (await File.ReadAllTextAsync(started)).Split(',');
        using var shell = Process.GetProcessById(int.Parse(identifiers[0], CultureInfo.InvariantCulture));
        using var child = OperatingSystem.IsWindows() ? Process.GetProcessById(int.Parse(identifiers[1], CultureInfo.InvariantCulture)) : null;
        await cancellation.CancelAsync();
        await Assert.That(async () => await running).Throws<OperationCanceledException>();
        await Assert.That(shell.HasExited).IsTrue();
        if (child is not null)
        {
            await Assert.That(child.HasExited).IsTrue();
        }
    }
}
