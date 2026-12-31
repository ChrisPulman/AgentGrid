// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;
using SkiaSharp;

namespace AgentGrid.Tests;

/// <summary>Runs the agents installed on this machine. These tests use the owner's accounts, so they only run on request.</summary>
[NotInParallel]
internal sealed class LiveAgentTests
{
    /// <summary>How long an agent may take.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromMinutes(4);

    /// <summary>How often to look for an approval.</summary>
    private static readonly TimeSpan _interval = TimeSpan.FromMilliseconds(100);

    /// <summary>Each installed agent answers, remembers the conversation and asks before it writes.</summary>
    /// <param name="kind">The agent.</param>
    /// <param name="model">The model.</param>
    /// <returns>The test.</returns>
    [Test]
    [Explicit]
    [Arguments(AgentKind.Claude, "haiku")]
    [Arguments(AgentKind.Codex, "")]
    internal async Task InstalledAgentWorks(AgentKind kind, string model)
    {
        using var folder = new TestFolder();
        using var workspace = new TestFolder();
        new NodeStore(folder.Path).SaveSettings(new() { Port = 0, DefaultFolder = workspace.Path });
        await using var host = NodeHost.TryStart(folder.Path)!;
        await using var master = new TestMaster(host.Endpoint);
        await master.ReadyAsync(kind, _patience);
        var agent = Array.Find(master.Catalog, agent => agent.Kind == kind && agent.IsUsable)!;
        var request = new RunRequest(
            Guid.NewGuid(),
            agent.Id,
            "Live",
            model,
            "low",
            PermissionLevel.Supervised,
            string.Empty,
            "End every answer with the word GRID.",
            "Remember the number 4817. Answer with OK only.",
            string.Empty,
            Guid.Empty,
            0);

        await FinishAsync(master, request);
        await Assert.That(master.Observer.GetText(request.RunId)).Contains("GRID");

        var followUp = request with
        {
            RunId = Guid.NewGuid(),
            SessionId = master.Observer.Session,
            Prompt = "Use a single file edit (Write or apply_patch) to create number.txt in the current folder containing only the number I gave you. Do not use shell commands or any other tools.",
        };
        var target = Path.Combine(workspace.Path, "number.txt");
        await FinishAsync(master, followUp, target);
        await Assert.That((await File.ReadAllTextAsync(target)).Trim()).IsEqualTo("4817");
        await Assert.That(master.Observer.Usage.OutputTokens).IsGreaterThan(0);
        await Assert.That(master.Observer.Approvals).IsEqualTo(1);
    }

    /// <summary>Claude plans a task, Codex does a part of it, and Claude uses the result.</summary>
    /// <returns>The test.</returns>
    [Test]
    [Explicit]
    internal async Task InstalledAgentsShareATask()
    {
        using var folder = new TestFolder();
        using var repository = await TestRepository.CreateAsync();
        var settings = new NodeSettings { Port = 0 };
        new NodeStore(folder.Path).SaveSettings(settings);
        await using var host = NodeHost.TryStart(folder.Path)!;
        await using var master = new TestMaster(host.Endpoint);
        await master.ReadyAsync(AgentKind.Claude, _patience);
        await master.ReadyAsync(AgentKind.Codex, _patience);
        var request = new TaskRequest(
            Guid.NewGuid(),
            "Have the Codex node create the file word.txt that contains one random English word of its choice. Then tell me the word.",
            [CreateProfile(master, settings.Id, AgentKind.Claude, "haiku")],
            [CreateProfile(master, settings.Id, AgentKind.Codex, string.Empty)],
            string.Empty,
            string.Empty) { Project = new(Guid.NewGuid(), "Words", string.Empty, [new(settings.Id, repository.Root)]) };
        await RunTaskAsync(master, request);
        await Assert.That(master.Observer.GetLane(request.TaskId, 1)).IsNotNull();
        var word = repository.Read("word.txt");
        await Assert.That(master.Observer.GetText(request.TaskId)).Contains(word.Trim());
    }

    /// <summary>An installed agent sees a picture and publishes its skills and MCP servers.</summary>
    /// <param name="kind">The agent.</param>
    /// <param name="model">The model.</param>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [Explicit]
    [Arguments(AgentKind.Claude, "haiku")]
    [Arguments(AgentKind.Codex, "")]
    internal async Task InstalledAgentSeesAPicture(AgentKind kind, string model)
    {
        const int Side = 64;
        using var folder = new TestFolder();
        using var workspace = new TestFolder();
        var settings = new NodeSettings { Port = 0, DefaultFolder = workspace.Path };
        new NodeStore(folder.Path).SaveSettings(settings);
        await using var host = NodeHost.TryStart(folder.Path)!;
        await using var master = new TestMaster(host.Endpoint);
        await master.ReadyAsync(kind, _patience);
        using var bitmap = new SKBitmap(Side, Side);
        bitmap.Erase(SKColors.Red);
        using var picture = bitmap.Encode(SKEncodedImageFormat.Png, Side);
        var content = picture.ToArray();
        var hash = Convert.ToHexStringLower(SHA256.HashData(content));
        await using (var stream = new MemoryStream(content))
        {
            await HostCalls.UploadAsync(master.Link, hash, stream, CancellationToken.None);
        }

        var agent = Array.Find(master.Catalog, agent => agent.Kind == kind && agent.IsUsable)!;
        await TestContext.Current!.OutputWriter.WriteLineAsync($"{agent.Skills.Length} skills, MCP servers: {string.Join(", ", agent.Servers)}");
        await Assert.That(agent.Skills.Length + agent.Servers.Length).IsGreaterThan(0);
        var request = new TaskRequest(
            Guid.NewGuid(),
            "Which color fills the attached picture? Answer with one English word.",
            [CreateProfile(master, settings.Id, kind, model)],
            [],
            string.Empty,
            string.Empty) { Attachments = [new(hash, "square.png", "image/png", content.Length)] };
        await RunTaskAsync(master, request);
        await Assert.That(master.Observer.GetText(request.TaskId)).Contains("red", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A host on another computer is paired and works on a project of this one. Set AGENTGRID_TICKET to the line that agentgrid-node pair shows.</summary>
    /// <returns>The test.</returns>
    [Test]
    [Explicit]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RemoteHostJoins() => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        using var masterFolder = new TestFolder();
        using var repository = await TestRepository.CreateAsync();
        var settings = new NodeSettings { Port = 0 };
        new NodeStore(folder.Path).SaveSettings(settings);
        await using var host = NodeHost.TryStart(folder.Path)!;
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var local = new LocalNode(null, folder.Path, settings.Id, settings.Name, host.Endpoint);
        await using var main = new MainViewModel(new(masterFolder.Path), new(), themes, local, AvaloniaScheduler.Instance);
        main.Ticket = Environment.GetEnvironmentVariable("AGENTGRID_TICKET") ?? string.Empty;
        await main.PairAsync();
        await Assert.That(main.PairingMessage).Contains("was added");
        static bool HasAgent(HostViewModel host) => Array.Exists([.. host.Nodes], static node => node.IsReady && !node.IsHosted);
        await Wait.UntilAsync(() => main.Hosts.Count == 2 && Array.TrueForAll([.. main.Hosts], HasAgent), _patience);
        main.Projects.Finder.Open();
        main.Projects.Finder.Folder = repository.Root;
        await main.Projects.Finder.UseFolderAsync();
        var leader = Array.Find([.. main.Settings.Nodes], node => node.HostId == settings.Id && node.IsReady && !node.IsHosted)!;
        var worker = Array.Find([.. main.Settings.Nodes], node => node.HostId != settings.Id && node.IsReady && !node.IsHosted)!;
        foreach (var node in main.Settings.Nodes)
        {
            node.Permission = node == worker ? PermissionLevel.AutoEdit : PermissionLevel.ReadOnly;
            node.IsWorker = node == worker;
            if ((node == leader) != node.IsOrchestrator)
            {
                main.ToggleOrchestrator(node);
            }
        }

        main.Composer.Prompt = "Delegate to the remote grid worker. Have it create system.txt with only its operating system name (Windows, Linux or macOS) "
            + "using a file edit. Do not use shell commands. Tell me what it says.";
        await main.SendAsync();
        await Assert.That(main.Error).IsEmpty();
        await Assert.That(main.Selected!.HostId).IsEqualTo(settings.Id);
        await CheckRemoteAsync(main, repository, worker);
    });

    /// <summary>Reports scheduling and approval state without including provider output on timeout.</summary>
    /// <param name="master">The isolated Master connection.</param>
    /// <param name="request">The live provider task.</param>
    /// <returns>The completed task check.</returns>
    /// <exception cref="TimeoutException">The live task did not finish before the deadline.</exception>
    private static async Task RunTaskAsync(TestMaster master, TaskRequest request)
    {
        var id = request.TaskId;
        var observer = master.Observer;
        await Assert.That(master.Link.StartTask(request)).IsTrue();
        try
        {
            await Wait.UntilAsync(() => observer.GetPhase(id) is { IsFinished: true }, _patience);
        }
        catch (OperationCanceledException error)
        {
            var status = master.Status;
            throw new TimeoutException(
                $"Leader {observer.GetPhase(id)}, worker {observer.GetPhase(id, 1)}, approval pending {observer.Approval > 0}, "
                + $"running {status.Running}/{status.Capacity}, queued {status.Queued}, pressure {status.Pressure}.", error);
        }

        await Assert.That(observer.GetMessage(id)).IsEmpty();
        await Assert.That(observer.GetPhase(id)).IsEqualTo(RunPhase.Completed);
    }

    /// <summary>Checks the paired worker and its delivered file without granting extra permissions.</summary>
    /// <param name="main">The isolated Master.</param>
    /// <param name="repository">The disposable project.</param>
    /// <param name="worker">The one selected installation on the paired host.</param>
    /// <returns>The remote delegation check.</returns>
    private static async Task CheckRemoteAsync(MainViewModel main, TestRepository repository, NodeViewModel worker)
    {
        var thread = main.Selected!;
        var remote = Array.Find([.. main.Hosts], static host => !host.IsLocal)!;
        try
        {
            await Wait.UntilAsync(() => !thread.IsActive || thread.Approvals.Count > 0, _patience);
            await Assert.That(thread.Approvals).IsEmpty();
            await Assert.That(thread.Main.Phase).IsEqualTo(RunPhase.Completed);
            var lane = Array.Find([.. thread.Lanes], item => item.Worker == (remote.Saved.Id, worker.InstallationId));
            await Assert.That(lane).IsNotNull();
            await Assert.That(lane!.Phase).IsEqualTo(RunPhase.Completed);
            await Assert.That(lane.Place).Contains(remote.Name);
            var system = repository.Read("system.txt").Trim();
            await Assert.That(remote.Platform).IsNotEqualTo(ExecutionPlatform.Unknown);
            await Assert.That(system).IsEqualTo(remote.Platform);
            await Assert.That(thread.Main.GetAnswer()).Contains(system);
        }
        finally
        {
            if (thread.IsActive)
            {
                main.Stop();
            }
        }
    }

    /// <summary>Creates the profile of an installed agent that may edit files without asking.</summary>
    /// <param name="master">The master.</param>
    /// <param name="hostId">The host.</param>
    /// <param name="kind">The agent.</param>
    /// <param name="model">The model.</param>
    /// <returns>The profile.</returns>
    private static NodeProfile CreateProfile(TestMaster master, Guid hostId, AgentKind kind, string model)
    {
        var agent = Array.Find(master.Catalog, agent => agent.Kind == kind && agent.IsUsable)!;
        return new(hostId, agent.Id, agent.Name, model, "low", PermissionLevel.AutoEdit, string.Empty, string.Empty);
    }

    /// <summary>Allows only one file edit on the supervised follow-up.</summary>
    /// <param name="master">The master.</param>
    /// <param name="request">The request.</param>
    /// <param name="target">The disposable file to create, or null for a read-only turn.</param>
    /// <returns>A task that ends with the run.</returns>
    private static async Task FinishAsync(TestMaster master, RunRequest request, string? target = null)
    {
        await Assert.That(master.Link.StartRun(request)).IsTrue();
        var handled = 0;
        using var timer = new PeriodicTimer(_interval);
        using var deadline = new CancellationTokenSource(_patience);
        while (master.Observer.GetPhase(request.RunId) is not { IsFinished: true })
        {
            var approval = master.Observer.Approval;
            if (approval > 0 && approval != handled)
            {
                var question = master.Observer.Question;
                var allow = handled == 0 && target is not null && question is { Questions.Length: 0, Activity.Title: "Edit" or "Write" }
                    && (question.Activity.Detail == target || question.Activity.Detail == Path.GetFileName(target));
                master.Link.ResolveApproval(request.RunId, approval, new(IsAllowed: allow, []));
                handled = approval;
                await Assert.That(allow).IsTrue();
            }

            _ = await timer.WaitForNextTickAsync(deadline.Token);
        }

        await Assert.That(master.Observer.GetMessage(request.RunId)).IsEmpty();
        await Assert.That(master.Observer.GetPhase(request.RunId)).IsEqualTo(RunPhase.Completed);
    }
}
