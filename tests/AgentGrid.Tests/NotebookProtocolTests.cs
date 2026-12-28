// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Terminals;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises notebook consent, replay safety and optional real kernels through authenticated node RPC.</summary>
[NotInParallel]
internal sealed class NotebookProtocolTests
{
    /// <summary>The protocol operation that retires the kernel.</summary>
    private const string CloseOperation = "close";

    /// <summary>The next execution count in a retained session.</summary>
    private const int SecondExecution = 2;

    /// <summary>Bytes per session identifier.</summary>
    private const int NonceLength = 16;

    /// <summary>The opt-in absolute Python interpreter containing jupyter_client and ipykernel.</summary>
    private const string PythonVariable = "AGENTGRID_NOTEBOOK_PYTHON";

    /// <summary>The requested local Jupyter kernelspec.</summary>
    private const string Kernel = "python3";

    /// <summary>The filename written by a running kernel before sleeping.</summary>
    private const string ProcessFile = "kernel-pid.txt";

    /// <summary>The marker which must not be written after kernel interruption.</summary>
    private const string CompletedFile = "completed.txt";

    /// <summary>The maximum retained plain-text notebook result.</summary>
    private const int MaximumOutput = 65_536;

    /// <summary>The test deadline including real kernel startup.</summary>
    private static readonly TimeSpan _deadline = TimeSpan.FromMinutes(2);

    /// <summary>The interval between authenticated status requests.</summary>
    private static readonly TimeSpan _pollInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>The time allowed for the whole kernel process tree to stop.</summary>
    private static readonly TimeSpan _stopDeadline = TimeSpan.FromSeconds(15);

    /// <summary>Per-run approval cannot replace the exact project grant from the node owner.</summary>
    /// <returns>The unconditional consent denial assertions.</returns>
    [Test]
    internal async Task ApprovalWithoutOwnerGrantIsDenied()
    {
        using var project = new TestFolder();
        await using var node = await CreateNodeAsync();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        using var timeout = new CancellationTokenSource(Wait.Patience);
        var request = Request(project.Path, Environment.ProcessPath!, "print('must not run')");
        var reply = await HostCalls.NotebookAsync(master.Link, request, timeout.Token);
        await Assert.That(reply.Running).IsFalse();
        await Assert.That(reply.Error).IsNotEmpty();
        await Assert.That(reply.Error.Contains("grant", StringComparison.OrdinalIgnoreCase)).IsTrue();
        await Assert.That(reply.Output).IsEmpty();
        await Assert.That(reply.Count).IsEqualTo(0);
    }

    /// <summary>An owner grant never authorizes an unapproved cell, even on a Full-permission node.</summary>
    /// <returns>The unconditional per-run approval denial assertions.</returns>
    [Test]
    internal async Task OwnerGrantWithoutRunApprovalIsDenied()
    {
        using var project = new TestFolder();
        await using var node = await CreateNodeAsync();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        using var timeout = new CancellationTokenSource(Wait.Patience);
        TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
        var request = Request(project.Path, Environment.ProcessPath!, "print('must not run')") with { Approved = false };
        var reply = await HostCalls.NotebookAsync(master.Link, request, timeout.Token);
        await Assert.That(reply.Running).IsFalse();
        await Assert.That(reply.Error).IsNotEmpty();
        await Assert.That(reply.Error.Contains("approv", StringComparison.OrdinalIgnoreCase)).IsTrue();
        await Assert.That(reply.Output).IsEmpty();
        await Assert.That(reply.Count).IsEqualTo(0);
    }

    /// <summary>Successive cells share one real kernel namespace and report monotonic execution counts.</summary>
    /// <returns>The opt-in real-kernel assertions.</returns>
    [Test]
    internal async Task LiveCellsKeepKernelState()
    {
        var python = Python();
        using var project = new TestFolder();
        await using var node = await CreateNodeAsync();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        using var timeout = new CancellationTokenSource(_deadline);
        TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
        var first = Request(project.Path, python, "counter = 40\nprint('state-initialized')");
        var initialized = await RunAsync(master.Link, first, timeout.Token);
        await Assert.That(initialized.Output).Contains("state-initialized");
        await Assert.That(initialized.Count).IsEqualTo(1);
        var second = first with { RunId = Guid.NewGuid(), Source = "counter += 2\nprint(f'stateful-value={counter}')" };
        var result = await RunAsync(master.Link, second, timeout.Token);
        await Assert.That(result.Output).Contains("stateful-value=42");
        await Assert.That(result.Count).IsEqualTo(SecondExecution);
        await Assert.That(result.Failed).IsFalse();
        var closed = await HostCalls.NotebookAsync(master.Link, first with { Operation = CloseOperation }, timeout.Token);
        await Assert.That(closed.Error).IsEmpty();
        await Assert.That(closed.Running).IsFalse();
    }

    /// <summary>Reconnect replay and conflicting duplicate requests cannot execute a cell twice or resurrect a closed kernel.</summary>
    /// <returns>The cached-result, conflicting-request and retired-session assertions.</returns>
    [Test]
    internal async Task LiveReplaySurvivesReconnectAndClose()
    {
        var python = Python();
        using var project = new TestFolder();
        await using var node = await CreateNodeAsync();
        using var timeout = new CancellationTokenSource(_deadline);
        var first = Request(project.Path, python, "counter = globals().get('counter', 0) + 1\nprint(f'counter={counter}')");
        NotebookReply result;
        await using (var initial = new TestMaster(node.Endpoint))
        {
            await initial.ReadyAsync();
            TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
            result = await RunAsync(initial.Link, first, timeout.Token);
        }

        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        var replay = await HostCalls.NotebookAsync(master.Link, first, timeout.Token);
        await Assert.That(replay.Error).IsEmpty();
        await Assert.That(replay.Running).IsFalse();
        await Assert.That(replay.Output).IsEqualTo(result.Output);
        await Assert.That(replay.Count).IsEqualTo(result.Count);
        var conflict = await HostCalls.NotebookAsync(master.Link, first with { Source = "counter = 999" }, timeout.Token);
        await Assert.That(conflict.Error).IsNotEmpty();
        var next = await RunAsync(master.Link, first with { RunId = Guid.NewGuid(), Source = "print(f'counter={counter}')" }, timeout.Token);
        await Assert.That(next.Output).Contains("counter=1");
        await Assert.That(next.Count).IsEqualTo(SecondExecution);
        var closed = await HostCalls.NotebookAsync(master.Link, first with { Operation = CloseOperation }, timeout.Token);
        await Assert.That(closed.Error).IsEmpty();
        var stale = await HostCalls.NotebookAsync(master.Link, first, timeout.Token);
        await Assert.That(stale.Error).IsNotEmpty();
        var poll = await HostCalls.NotebookAsync(master.Link, first with { Operation = "poll" }, timeout.Token);
        await Assert.That(poll.Error).IsNotEmpty();
    }

    /// <summary>A real kernel's stdout is retained within the wire limit and cell errors remain plain results.</summary>
    /// <returns>The output-bound and failed-cell assertions.</returns>
    [Test]
    internal async Task LiveOutputIsBoundedAndErrorsAreReported()
    {
        var python = Python();
        using var project = new TestFolder();
        await using var node = await CreateNodeAsync();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        using var timeout = new CancellationTokenSource(_deadline);
        TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
        var request = Request(project.Path, python, "print('x' * 100000)\nprint('unretained-tail-marker')");
        var result = await RunAsync(master.Link, request, timeout.Token);
        await Assert.That(result.Output.Length).IsLessThanOrEqualTo(MaximumOutput);
        await Assert.That(result.Output).StartsWith("xxxx").And.DoesNotContain("unretained-tail-marker");
        await Assert.That(result.Failed).IsFalse();
        var failed = await RunAsync(master.Link, request with { RunId = Guid.NewGuid(), Source = "raise ValueError('plain-notebook-error')" }, timeout.Token);
        await Assert.That(failed.Failed).IsTrue();
        await Assert.That(failed.Output).Contains("ValueError").And.Contains("plain-notebook-error");
        await Assert.That(failed.Count).IsEqualTo(SecondExecution);
    }

    /// <summary>Closing a busy session interrupts the actual kernel process rather than just hiding its result.</summary>
    /// <returns>The process shutdown and retired-session assertions.</returns>
    [Test]
    internal async Task LiveCloseInterruptsWholeKernel()
    {
        var python = Python();
        using var project = new TestFolder();
        await using var node = await CreateNodeAsync();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        using var timeout = new CancellationTokenSource(_deadline);
        TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
        var request = Request(project.Path, python, SleepingSource());
        var started = await HostCalls.NotebookAsync(master.Link, request, timeout.Token);
        await Assert.That(started.Error).IsEmpty();
        await Assert.That(started.Running).IsTrue();
        var process = await KernelProcessAsync(project.Path, timeout.Token);
        var watch = Stopwatch.GetTimestamp();
        var closed = await HostCalls.NotebookAsync(master.Link, request with { Operation = CloseOperation }, timeout.Token);
        await Assert.That(closed.Error).IsEmpty();
        await Assert.That(closed.Running).IsFalse();
        await Wait.UntilAsync(() => !IsRunning(process), _stopDeadline);
        await Assert.That(Stopwatch.GetElapsedTime(watch)).IsLessThan(_stopDeadline);
        await Assert.That(File.Exists(Path.Combine(project.Path, CompletedFile))).IsFalse();
        var replay = await HostCalls.NotebookAsync(master.Link, request, timeout.Token);
        await Assert.That(replay.Error).IsNotEmpty();
    }

    /// <summary>Revoking the exact owner grant denies later operations and stops an already-running kernel.</summary>
    /// <returns>The revocation and real process shutdown assertions.</returns>
    [Test]
    internal async Task LiveRevocationStopsExistingKernel()
    {
        var python = Python();
        using var project = new TestFolder();
        await using var node = await CreateNodeAsync();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        using var timeout = new CancellationTokenSource(_deadline);
        TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
        var request = Request(project.Path, python, SleepingSource());
        var started = await HostCalls.NotebookAsync(master.Link, request, timeout.Token);
        await Assert.That(started.Error).IsEmpty();
        await Assert.That(started.Running).IsTrue();
        var process = await KernelProcessAsync(project.Path, timeout.Token);
        TerminalConsent.Set(node.Folder, project.Path, string.Empty, false);
        var denied = await HostCalls.NotebookAsync(master.Link, request with { Operation = "poll" }, timeout.Token);
        await Assert.That(denied.Error).IsNotEmpty();
        await Wait.UntilAsync(() => !IsRunning(process), _stopDeadline);
        var replay = await HostCalls.NotebookAsync(master.Link, request, timeout.Token);
        await Assert.That(replay.Error).IsNotEmpty();
        await Assert.That(File.Exists(Path.Combine(project.Path, CompletedFile))).IsFalse();
    }

    /// <summary>Starts a node whose policy permits notebooks, leaving explicit consent gates under test.</summary>
    /// <returns>The restarted isolated node.</returns>
    private static async Task<TestNode> CreateNodeAsync()
    {
        var node = new TestNode();
        try
        {
            node.Store.SaveSettings(node.Settings with { Limits = node.Settings.Limits with { MaxPermission = PermissionLevel.Full } });
            await node.RestartAsync();
            return node;
        }
        catch
        {
            await node.DisposeAsync();
            throw;
        }
    }

    /// <summary>Requires an explicit local Python environment only for real execution tests.</summary>
    /// <returns>The configured absolute interpreter path.</returns>
    /// <exception cref="IOException">The configured interpreter is unavailable.</exception>
    private static string Python()
    {
        var path = Environment.GetEnvironmentVariable(PythonVariable) ?? string.Empty;
        Skip.When(path.Length == 0, "Set AGENTGRID_NOTEBOOK_PYTHON to an absolute Python with jupyter_client and ipykernel to run real notebook protocol tests.");
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
        {
            throw new IOException("AGENTGRID_NOTEBOOK_PYTHON must identify an existing absolute Python interpreter.");
        }

        return path;
    }

    /// <summary>Creates an explicitly approved run in a new stateful kernel.</summary>
    /// <param name="folder">The exact locally granted project.</param>
    /// <param name="interpreter">The absolute Python executable.</param>
    /// <param name="source">The approved Python cell.</param>
    /// <returns>The immutable run request.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static NotebookRequest Request(string folder, string interpreter, string source) => new("run")
    {
        SessionId = new(RandomNumberGenerator.GetBytes(NonceLength)), RunId = Guid.NewGuid(), Folder = folder, Interpreter = interpreter, Kernel = Kernel, Source = source, Approved = true,
    };

    /// <summary>Dispatches once and maintains the same run's lease while waiting for its terminal result.</summary>
    /// <param name="link">The authenticated node connection.</param>
    /// <param name="request">The uniquely identified approved cell.</param>
    /// <param name="token">The test deadline.</param>
    /// <returns>The complete bounded result.</returns>
    private static async Task<NotebookReply> RunAsync(NodeLink link, NotebookRequest request, CancellationToken token)
    {
        var reply = await HostCalls.NotebookAsync(link, request, token);
        await Assert.That(reply.Error).IsEmpty();
        await Assert.That(reply.Running).IsTrue();
        using var timer = new PeriodicTimer(_pollInterval);
        while (reply.Running)
        {
            _ = await timer.WaitForNextTickAsync(token);
            reply = await HostCalls.NotebookAsync(link, request with { Operation = "poll", Approved = false }, token);
            await Assert.That(reply.Error).IsEmpty();
        }

        return reply;
    }

    /// <summary>Creates an observable long-running kernel cell with a forbidden post-interruption marker.</summary>
    /// <returns>The explicitly approved test source.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string SleepingSource() => $"import os, time\nfrom pathlib import Path\nPath('{ProcessFile}').write_text(str(os.getpid()))\n"
        + $"time.sleep(120)\nPath('{CompletedFile}').write_text('unexpected')";

    /// <summary>Waits until the real kernel has entered its long-running cell.</summary>
    /// <param name="folder">The disposable kernel working directory.</param>
    /// <param name="token">The test deadline.</param>
    /// <returns>The actual kernel process identifier.</returns>
    private static async Task<int> KernelProcessAsync(string folder, CancellationToken token)
    {
        var path = Path.Combine(folder, ProcessFile);
        await Wait.UntilAsync(() => File.Exists(path) && new FileInfo(path).Length > 0);
        return int.Parse(await File.ReadAllTextAsync(path, token), CultureInfo.InvariantCulture);
    }

    /// <summary>Checks whether an observed real kernel process still exists.</summary>
    /// <param name="id">The recorded process identifier.</param>
    /// <returns>Whether the process remains alive.</returns>
    private static bool IsRunning(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
