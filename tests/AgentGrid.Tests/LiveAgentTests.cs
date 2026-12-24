// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using SkiaSharp;

namespace AgentGrid.Tests;

/// <summary>Runs the agents installed on this machine. These tests use the owner's accounts, so they only run on request.</summary>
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
            Prompt = "Create the file number.txt in the current folder. It must contain only the number I gave you. Do it now.",
        };
        await FinishAsync(master, followUp);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(workspace.Path, "number.txt"))).Contains("4817");
        await Assert.That(master.Observer.Usage.OutputTokens).IsGreaterThan(0);
        await Assert.That(master.Observer.Approvals).IsGreaterThan(0);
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
        _ = master.Link.StartTask(request);
        await Wait.UntilAsync(() => master.Observer.GetPhase(request.TaskId) is { IsFinished: true }, _patience);

        await Assert.That(master.Observer.GetMessage(request.TaskId)).IsEmpty();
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
        _ = master.Link.StartTask(request);
        await Wait.UntilAsync(() => master.Observer.GetPhase(request.TaskId) is { IsFinished: true }, _patience);
        await Assert.That(master.Observer.GetMessage(request.TaskId)).IsEmpty();
        await Assert.That(master.Observer.GetText(request.TaskId)).Contains("red", StringComparison.OrdinalIgnoreCase);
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

    /// <summary>Runs a request to its end and allows everything it asks for.</summary>
    /// <param name="master">The master.</param>
    /// <param name="request">The request.</param>
    /// <returns>A task that ends with the run.</returns>
    private static async Task FinishAsync(TestMaster master, RunRequest request)
    {
        _ = master.Link.StartRun(request);
        using var timer = new PeriodicTimer(_interval);
        using var deadline = new CancellationTokenSource(_patience);
        while (master.Observer.GetPhase(request.RunId) is not { IsFinished: true })
        {
            if (master.Observer.Approval > 0)
            {
                _ = master.Link.ResolveApproval(request.RunId, master.Observer.Approval, allowed: true);
            }

            _ = await timer.WaitForNextTickAsync(deadline.Token);
        }

        await Assert.That(master.Observer.GetMessage(request.RunId)).IsEmpty();
        await Assert.That(master.Observer.GetPhase(request.RunId)).IsEqualTo(RunPhase.Completed);
    }
}
