// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Verifies recovery of a genuinely compacted Codex session after a Master restart.</summary>
internal sealed partial class LiveHandoffTests
{
    /// <summary>The provider thread identifier field.</summary>
    private const string ThreadKey = "threadId";

    /// <summary>The sequence numbers used only in this disposable server.</summary>
    private const int Initialize = 1;

    /// <summary>The request to open this test's conversation.</summary>
    private const int Resume = 2;

    /// <summary>The request to compact the open conversation.</summary>
    private const int Compact = 3;

    /// <summary>Starts a new local conversation, shuts down the Master, compacts and restores the original session.</summary>
    /// <returns>The live verification.</returns>
    [Test]
    [Explicit]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SwitchAfterCodexCompaction() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var project = await TestRepository.CreateAsync();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        const int maximumCpu = 100;
        var settings = new NodeSettings { Name = "Compaction host", Port = 0, DefaultFolder = project.Root, Limits = new(1, maximumCpu, 0, 1, PermissionLevel.ReadOnly) };
        new NodeStore(folder.Path).SaveSettings(settings);
        IAgentDriver[] drivers = [new ClaudeDriver(), new CodexDriver()];
        await using var node = NodeHost.TryStart(folder.Path, drivers, sampler: new FakeSampler())!;
        var store = new MasterStore(folder.Path);
        var marker = Guid.NewGuid().ToString("N");
        Guid task;
        string session;
        AgentSpec account;
        await using (var main = CreateMaster(folder, settings, node, store, themes))
        {
            await Wait.UntilAsync(() => Find(main, AgentKind.Codex) is not null && Find(main, AgentKind.Claude) is not null, _deadline);
            main.Projects.Open(new(Guid.NewGuid(), "Compaction project", string.Empty, [new(settings.Id, project.Root)]));
            var codex = Find(main, AgentKind.Codex)!;
            SelectLeader(main, codex);

            // Require the compacted session and portable history to work without memory recall.
            main.Composer.SharedMemory = false;
            main.Composer.Prompt = $"Remember the test word {marker} in this conversation. Preserve it in any summary for later recall. Reply READY without tools or files.";
            await main.SendAsync();
            var source = main.Selected!;
            await Wait.UntilAsync(() => !source.IsActive, _deadline);
            await Assert.That(source.Leader!.InstallationId).IsEqualTo(codex.InstallationId);
            await Assert.That(source.Main.GetAnswer()).Contains("READY");
            session = source.Session;
            task = source.TaskId;
            account = AgentLocator.FindAll(settings, drivers).Find(item => item.Id == codex.InstallationId)!;
        }

        await Assert.That(Guid.TryParse(session, out _)).IsTrue();
        await CompactAsync(account, project.Root, session);
        await using var restored = CreateMaster(folder, settings, node, store, themes);
        await Wait.UntilAsync(() => Find(restored, AgentKind.Claude) is not null && Find(restored, AgentKind.Codex) is not null, _deadline);
        var retained = Array.Find([.. restored.Threads], thread => thread.TaskId == task)!;
        restored.Open(retained);
        await Assert.That(retained.Session == session).IsTrue();
        var original = Array.Find([.. restored.Hosts[0].Nodes], item => item.InstallationId == account.Id)!;
        var destination = Find(restored, AgentKind.Claude)!;
        if (!destination.IsOrchestrator)
        {
            restored.ToggleOrchestrator(destination);
        }

        await CheckContinuationAsync(restored, retained, destination, original, marker, sharedMemory: false);
    });

    /// <summary>Opens the same isolated profile each time.</summary>
    /// <param name="folder">The disposable node folder.</param>
    /// <param name="settings">The host identity.</param>
    /// <param name="node">The live host.</param>
    /// <param name="store">The durable Master store.</param>
    /// <param name="themes">The test theme service.</param>
    /// <returns>The Master.</returns>
    private static MainViewModel CreateMaster(TestFolder folder, NodeSettings settings, NodeHost node, MasterStore store, ThemeService themes)
    {
        var local = new LocalNode(null, folder.Path, settings.Id, settings.Name, node.Endpoint)
        {
            LoadRegistry = RegistrySample.LoadAsync,
            Startup = new FakeStartup(),
            Tailnet = new FakeTailnet(),
            Access = new FakeAccess(),
        };
        return new(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
    }

    /// <summary>Allows only the selected Codex installation to create the disposable session.</summary>
    /// <param name="main">The test Master.</param>
    /// <param name="codex">The intended leader.</param>
    private static void SelectLeader(MainViewModel main, NodeViewModel codex)
    {
        foreach (var candidate in main.Hosts[0].Nodes)
        {
            candidate.Permission = PermissionLevel.ReadOnly;
            candidate.IsWorker = false;
            if (candidate.IsOrchestrator != (candidate == codex))
            {
                main.ToggleOrchestrator(candidate);
            }
        }
    }

    /// <summary>Requests compaction from a fresh app server for the exact native thread created above.</summary>
    /// <param name="agent">The verified installation.</param>
    /// <param name="folder">The disposable checkout.</param>
    /// <param name="session">The new conversation only.</param>
    /// <returns>The completed provider operation.</returns>
    private static async Task CompactAsync(AgentSpec agent, string folder, string session)
    {
        using var deadline = new CancellationTokenSource(_deadline);
        var token = deadline.Token;
        await using var server = AgentProcess.Start(agent, folder, ["app-server"]);
        await server.WriteAsync(
            Initialize,
            static (writer, id) =>
            {
                writer.WriteNumber(JsonNames.Id, id);
                writer.WriteString(JsonNames.Method, "initialize");
                writer.WriteStartObject(JsonNames.Params);
                writer.WriteStartObject("clientInfo");
                writer.WriteString("name", "agentgrid");
                writer.WriteString("version", "1.0.0");
                writer.WriteEndObject();
                writer.WriteEndObject();
            },
            token);
        await ExpectResponseAsync(server, Initialize, token);
        await server.WriteAsync(0, static (writer, _) => writer.WriteString(JsonNames.Method, "initialized"), token);
        await server.WriteAsync(
            session,
            static (writer, thread) =>
            {
                writer.WriteNumber(JsonNames.Id, Resume);
                writer.WriteString(JsonNames.Method, "thread/resume");
                writer.WriteStartObject(JsonNames.Params);
                writer.WriteString(ThreadKey, thread);
                writer.WriteString("approvalPolicy", "never");
                writer.WriteString("sandbox", "read-only");
                writer.WriteBoolean("excludeTurns", true);
                writer.WriteEndObject();
            },
            token);
        await ExpectResponseAsync(server, Resume, token);
        await server.WriteAsync(
            session,
            static (writer, thread) =>
            {
                writer.WriteNumber(JsonNames.Id, Compact);
                writer.WriteString(JsonNames.Method, "thread/compact/start");
                writer.WriteStartObject(JsonNames.Params);
                writer.WriteString(ThreadKey, thread);
                writer.WriteEndObject();
            },
            token);
        await VerifyCompletionAsync(server, session, token);
    }

    /// <summary>Matches only numeric client request identifiers.</summary>
    /// <param name="root">The incoming message.</param>
    /// <param name="id">The expected identifier.</param>
    /// <returns>Whether the reply matches.</returns>
    private static bool IsReply(JsonElement root, int id) =>
        root.TryGetProperty(JsonNames.Id, out var value) && value.ValueKind == JsonValueKind.Number && value.GetInt32() == id;

    /// <summary>Checks a reply without logging any provider data.</summary>
    /// <param name="server">The subprocess.</param>
    /// <param name="id">The expected reply.</param>
    /// <param name="token">The test deadline.</param>
    /// <returns>The acknowledgement.</returns>
    /// <exception cref="IOException">The provider closed the pipe.</exception>
    private static async Task ExpectResponseAsync(AgentProcess server, int id, CancellationToken token)
    {
        while (await server.ReadMessageAsync(token))
        {
            using var document = JsonDocument.Parse(server.Line);
            var root = document.RootElement;
            if (!IsReply(root, id))
            {
                continue;
            }

            await Assert.That(root.TryGetProperty("result", out _)).IsTrue();
            return;
        }

        throw new IOException("Codex closed before acknowledging the request.");
    }

    /// <summary>Requires a completed compaction item and a successful matching turn.</summary>
    /// <param name="server">The subprocess.</param>
    /// <param name="session">The freshly seeded session.</param>
    /// <param name="token">The test deadline.</param>
    /// <returns>The assertions.</returns>
    /// <exception cref="IOException">The server ended without a completed compaction.</exception>
    private static async Task VerifyCompletionAsync(AgentProcess server, string session, CancellationToken token)
    {
        string? turnId = null;
        var accepted = false;
        while (await server.ReadMessageAsync(token))
        {
            using var document = JsonDocument.Parse(server.Line);
            var root = document.RootElement;
            if (IsReply(root, Compact))
            {
                await Assert.That(root.TryGetProperty("result", out _)).IsTrue();
                accepted = true;
                continue;
            }

            if (!root.TryGetProperty(JsonNames.Params, out var data) || !data.TryGetProperty(ThreadKey, out var thread) || !thread.ValueEquals(session))
            {
                continue;
            }

            var method = root.GetProperty(JsonNames.Method).GetString();
            if (method == "item/completed" && data.GetProperty("item").GetProperty("type").ValueEquals("contextCompaction"))
            {
                turnId = data.GetProperty("turnId"u8).GetString();
            }
            else if (method == "turn/completed")
            {
                var turn = data.GetProperty("turn");
                await Assert.That(accepted).IsTrue();
                await Assert.That(turnId).IsNotNull();
                await Assert.That(turn.GetProperty(JsonNames.Id).ValueEquals(turnId)).IsTrue();
                await Assert.That(turn.GetProperty("status").ValueEquals("completed")).IsTrue();
                return;
            }
        }

        throw new IOException("Codex ended without completing compaction.");
    }
}
