// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>
/// Checks that a stop reaches every program, and that a program which is left behind keeps nobody waiting.
/// Agents let other programs go first, so their tests run alone. Otherwise they could wait for the other tests.
/// </summary>
internal sealed class StopTests
{
    /// <summary>The file that a program writes when it was not stopped.</summary>
    private const string Late = "late.txt";

    /// <summary>The file that tells that the program runs.</summary>
    private const string Started = "started.txt";

    /// <summary>The file that a program waits for before it writes its last one.</summary>
    private const string Go = "go.txt";

    /// <summary>The program for Windows. It gives up after half a minute, so nothing stays when a test fails.</summary>
    private const string Program = "program.cmd";

    /// <summary>The same program for a shell.</summary>
    private const string Script = "program.sh";

    /// <summary>More time than a program needs to see the file that it waits for.</summary>
    private static readonly TimeSpan _longerThanProgram = TimeSpan.FromSeconds(3);

    /// <summary>Less time than the program needs that an agent leaves behind.</summary>
    private static readonly TimeSpan _shorterThanRest = TimeSpan.FromSeconds(20);

    /// <summary>
    /// A stopped command takes its programs along, also those that the system no longer connects with it: one whose starter has ended, and one that Git Bash has started.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="isWindowsOnly">Whether only Windows can do this.</param>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [Arguments("sh program.sh; echo late > late.txt", false)]
    [Arguments("(sh program.sh) & true", true)]
    [Arguments("cmd //c .\\\\program.cmd; true", true)]
    [Arguments("(cmd //c .\\\\program.cmd) & true", true)]
    internal async Task StoppedCommandTakesEveryProgramAlong(string command, bool isWindowsOnly)
    {
        Skip.When(isWindowsOnly && !OperatingSystem.IsWindows(), "Only Windows has jobs.");
        using var repository = await TestRepository.CreateAsync();
        using var stop = new CancellationTokenSource();
        await WriteProgramsAsync(repository.Root);
        var running = Git.RunAsync(repository.Root, ["-c", $"alias.slow=!{command}", "slow"], stop.Token);
        await WaitForProgramAsync(repository.Root);
        await stop.CancelAsync();
        await Assert.That(async () => await running).Throws<OperationCanceledException>();
        await RequireSilenceAsync(repository.Root);
    }

    /// <summary>A stopped program from the Microsoft Store takes its programs along, although Windows does not count them as its own.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task StoppedStoreProgramTakesEveryProgramAlong()
    {
        var store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "pwsh.exe");
        Skip.Unless(OperatingSystem.IsWindows() && File.Exists(store), "PowerShell from the Microsoft Store is not on this computer.");
        using var folder = new TestFolder();
        using var stop = new CancellationTokenSource();
        await WriteProgramsAsync(folder.Path);
        var start = new ProcessStartInfo(store, ["-NoProfile", "-Command", $"& '{Path.Combine(folder.Path, Program)}'"])
        {
            WorkingDirectory = folder.Path,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        var running = ToolProcess.RunAsync(start, stop.Token);
        await WaitForProgramAsync(folder.Path);
        await stop.CancelAsync();
        await Assert.That(async () => await running).Throws<OperationCanceledException>();
        await RequireSilenceAsync(folder.Path);
    }

    /// <summary>An agent whose work is stopped takes its programs along, even when it has ended by itself.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [NotInParallel]
    internal async Task StoppedAgentTakesEveryProgramAlong()
    {
        Skip.Unless(OperatingSystem.IsWindows(), "Only Windows has jobs.");
        using var folder = new TestFolder();
        using var stop = new CancellationTokenSource();
        await WriteProgramsAsync(folder.Path);
        var agent = Start(folder, $@"cmd /c start /b cmd /c .\{Program}");
        await WaitForProgramAsync(folder.Path);
        await stop.CancelAsync();
        await Assert.That(async () => await agent.ReadLineAsync(stop.Token)).Throws<OperationCanceledException>();
        await agent.DisposeAsync();
        await RequireSilenceAsync(folder.Path);
    }

    /// <summary>The end of an agent does not wait for a program that it leaves behind with its error output.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [NotInParallel]
    internal async Task RestOfAnAgentKeepsNobodyWaiting()
    {
        using var folder = new TestFolder();
        var rest = OperatingSystem.IsWindows() ? "cmd /c start /b /d %SystemRoot% ping -n 40 127.0.0.1 > nul &" : "sleep 40 > /dev/null &";
        var agent = Start(folder, $"{rest} echo started > started.txt");
        await WaitForProgramAsync(folder.Path);
        var start = Stopwatch.GetTimestamp();
        await agent.DisposeAsync();
        await Assert.That(Stopwatch.GetElapsedTime(start)).IsLessThan(_shorterThanRest);
    }

    /// <summary>Writes the programs that say when they run and then wait.</summary>
    /// <param name="folder">The folder to write to.</param>
    /// <returns>A task that ends when they are there.</returns>
    private static async Task WriteProgramsAsync(string folder)
    {
        await File.WriteAllTextAsync(
            Path.Combine(folder, Program),
            """
            @echo off
            echo started > started.txt
            for /l %%i in (1,1,30) do (
              if exist go.txt echo late > late.txt
              if exist go.txt exit
              ping -n 2 127.0.0.1 > nul
            )

            """);
        await File.WriteAllTextAsync(
            Path.Combine(folder, Script),
            "echo started > started.txt\nfor i in 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15; do\n  if [ -f go.txt ]; then echo late > late.txt; exit; fi\n  sleep 2\ndone\n");
    }

    /// <summary>Waits until a program runs.</summary>
    /// <param name="folder">The folder it works in.</param>
    /// <returns>A task that ends when it runs.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task WaitForProgramAsync(string folder) => Wait.UntilAsync(() => File.Exists(Path.Combine(folder, Started)));

    /// <summary>Checks that no program is left that writes to a folder.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>A task that ends with the check.</returns>
    private static async Task RequireSilenceAsync(string folder)
    {
        await File.WriteAllTextAsync(Path.Combine(folder, Go), string.Empty);
        await Task.Delay(_longerThanProgram);
        await Assert.That(File.Exists(Path.Combine(folder, Late))).IsFalse();
    }

    /// <summary>Starts a shell in place of an agent.</summary>
    /// <param name="folder">The folder to work in.</param>
    /// <param name="command">What the shell runs.</param>
    /// <returns>The running shell.</returns>
    private static AgentProcess Start(TestFolder folder, string command)
    {
        var isWindows = OperatingSystem.IsWindows();
        var script = Path.Combine(folder.Path, isWindows ? "agent.cmd" : "agent.sh");
        File.WriteAllText(script, isWindows ? $"@echo off\r\n{command}\r\n" : $"{command}\n");
        var agent = new AgentSpec("shell", AgentKind.Claude, "Shell", isWindows ? "cmd.exe" : "/bin/sh", new Dictionary<string, string>());
        return AgentProcess.Start(agent, folder.Path, isWindows ? ["/c", script] : [script]);
    }
}
