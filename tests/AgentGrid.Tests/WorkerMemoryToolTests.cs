// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises live per-turn MCP endpoints during concurrent scripted worker runs.</summary>
internal sealed class WorkerMemoryToolTests
{
    /// <summary>Write-capable worker.</summary>
    private const int Writer = 2;

    /// <summary>Read-only worker.</summary>
    private const int Reader = 3;

    /// <summary>Shared synthetic search term.</summary>
    private const string Topic = "greenhouse valves";

    /// <summary>Worker contribution.</summary>
    private const string Fact = "The greenhouse valves use copper seals.";

    /// <summary>Master contribution.</summary>
    private const string Additional = "The greenhouse valves require ceramic fittings.";

    /// <summary>Forbidden contribution.</summary>
    private const string Forbidden = "The greenhouse valves use tin handles.";

    /// <summary>Name advertised to every local worker.</summary>
    private const string RecallName = "agentgrid_recall";

    /// <summary>Name available to writable workers only.</summary>
    private const string RememberName = "agentgrid_remember";

    /// <summary>Recall tool invocation.</summary>
    private const string Recall = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"agentgrid_recall","arguments":{"query":"greenhouse valves"}}}""";

    /// <summary>Loopback tool client with redirects and external proxies disabled.</summary>
    private static HttpClient _client = null!;

    /// <summary>Creates the dedicated pool at the start of the test class.</summary>
    [Before(HookType.Class)]
    public static void SetupHttp() => _client = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false, CheckCertificateRevocationList = true });

    /// <summary>Closes the loopback client after all provider rows.</summary>
    [After(HookType.Class)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void DisposeHttp() => _client.Dispose();

    /// <summary>Local worker tools must enforce permissions and see live changes before their turns end.</summary>
    /// <param name="kind">The advertised provider.</param>
    /// <returns>The cross-node checks.</returns>
    [Test]
    [Arguments(AgentKind.Claude)]
    [Arguments(AgentKind.Codex)]
    [Arguments(AgentKind.Copilot)]
    [Arguments(AgentKind.Grok)]
    [Arguments(AgentKind.OpenCode)]
    [Arguments(AgentKind.Antigravity)]
    [Arguments(AgentKind.Muse)]
    [Arguments(AgentKind.Pi)]
    [Arguments(AgentKind.Fx)]
    [Arguments(AgentKind.Kiro)]
    [Arguments(AgentKind.Other)]
    internal async Task ConcurrentTools(AgentKind kind)
    {
        await using var grid = new TestGrid();
        grid.Nodes.Add(new("Master"));
        grid.Nodes.Add(new("Leader"));
        grid.Nodes.Add(new(new FakeSampler(), nameof(Writer), kind, false));
        grid.Nodes.Add(new(new FakeSampler(), nameof(Reader), kind, false));
        foreach (var node in grid.Nodes)
        {
            var connection = new TestMaster(node.Endpoint);
            grid.Masters.Add(connection);
            await connection.ReadyAsync(node.Driver.Kind, Wait.Patience);
        }

        grid.Introduce("127.0.0.1");
        var writer = grid.Nodes[Writer].Driver;
        var reader = grid.Nodes[Reader].Driver;
        writer.IsStuck = true;
        reader.IsStuck = true;
        const string plan = """{"tasks":[{"id":"write","node":"n1","prompt":"Record fittings."},{"id":"read","node":"n2","prompt":"Inspect fittings."}]}""";
        var task = grid.Create(FakeDriver.PlanMark + plan, [1], [Writer, Reader]) with
        {
            SharedMemory = true,
            Workers = [grid.Profile(Writer), grid.Profile(Reader) with { Permission = PermissionLevel.ReadOnly }],
        };
        var master = grid.Masters[1];
        _ = master.Link.StartTask(task);
        await Wait.UntilAsync(() => !writer.Requests.IsEmpty && !reader.Requests.IsEmpty);
        var writeTurn = writer.Requests.ToArray()[0];
        var readTurn = reader.Requests.ToArray()[0];
        await Assert.That(writeTurn.Instructions).Contains(RecallName).And.Contains(RememberName);
        await Assert.That(readTurn.Instructions).Contains(RecallName).And.DoesNotContain(RememberName);
        var writable = writeTurn.MemoryEndpoint;
        var readOnly = readTurn.MemoryEndpoint;
        await Assert.That(writable).IsNotEmpty().And.IsNotEqualTo(readOnly);
        await Assert.That(readOnly).IsNotEmpty();
        var client = _client;
        using var deadline = new CancellationTokenSource(Wait.Patience);
        await VerifySharingAsync(master, task.TaskId, client, writable, readOnly, deadline.Token);
        master.Link.CancelRun(task.TaskId);
        await master.ReachAsync(task.TaskId, RunPhase.Cancelled);
        await CheckClosedAsync(client, writable, deadline.Token);
        await CheckClosedAsync(client, readOnly, deadline.Token);
    }

    /// <summary>Waits for asynchronous bridge disposal and checks that no listener serves the capability.</summary>
    /// <param name="client">Loopback transport.</param>
    /// <param name="endpoint">Cancelled run's capability.</param>
    /// <param name="token">Bounded test lifetime.</param>
    /// <returns>The closed listener checks.</returns>
    private static async Task CheckClosedAsync(HttpClient client, string endpoint, CancellationToken token)
    {
        const int pollMilliseconds = 100;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(pollMilliseconds));
        while (await timer.WaitForNextTickAsync(token))
        {
            try
            {
                _ = await InvokeAsync(client, endpoint, Recall, token);
            }
            catch (HttpRequestException error)
            {
                await Assert.That(error.StatusCode).IsNull();
                return;
            }
        }
    }

    /// <summary>Exercises round trips in both directions and an explicit authorization failure.</summary>
    /// <param name="master">Connection to the current owner.</param>
    /// <param name="id">Task identifier.</param>
    /// <param name="client">Loopback-only client.</param>
    /// <param name="writable">Writer capability.</param>
    /// <param name="readOnly">Reader capability.</param>
    /// <param name="token">Test deadline.</param>
    /// <returns>The live authorization checks.</returns>
    private static async Task VerifySharingAsync(TestMaster master, Guid id, HttpClient client, string writable, string readOnly, CancellationToken token)
    {
        const int denied = -32_602;
        const string list = """{"jsonrpc":"2.0","id":3,"method":"tools/list"}""";
        const string result = "result";
        var readerTools = await InvokeAsync(client, readOnly, list, token);
        var names = readerTools.GetProperty(result).GetProperty("tools");
        await Assert.That(names.GetArrayLength()).IsEqualTo(1);
        await Assert.That(names[0].GetProperty("name").GetString()).IsEqualTo(RecallName);
        var contribution = await InvokeAsync(client, writable, Remember(Fact), token);
        await Assert.That(contribution.TryGetProperty(result, out _)).IsTrue();
        var refused = await InvokeAsync(client, readOnly, Remember(Forbidden), token);
        await Assert.That(refused.GetProperty("error").GetProperty("code").GetInt32()).IsEqualTo(denied);
        var records = await HostCalls.MemoryAsync(master.Link, id, "recall", Topic, token);
        await Assert.That(records).Contains(Fact).And.DoesNotContain(Forbidden);
        _ = await HostCalls.MemoryAsync(master.Link, id, "remember", Additional, token);
        foreach (var endpoint in new[] { writable, readOnly })
        {
            var recall = await InvokeAsync(client, endpoint, Recall, token);
            var text = recall.GetProperty(result).GetProperty("content")[0].GetProperty("text").GetString();
            await Assert.That(text).Contains(Fact).And.Contains(Additional).And.DoesNotContain(Forbidden);
        }
    }

    /// <summary>Builds a write request for a fixed synthetic fact.</summary>
    /// <param name="fact">Test data.</param>
    /// <returns>The tool request.</returns>
    private static string Remember(string fact) =>
        $$$$"""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"{{{{RememberName}}}}","arguments":{"text":"{{{{fact}}}}"}}}""";

    /// <summary>Calls the exact capability supplied to the active worker.</summary>
    /// <param name="client">Test transport.</param>
    /// <param name="endpoint">Run-local capability.</param>
    /// <param name="json">Request.</param>
    /// <param name="token">Test deadline.</param>
    /// <returns>The response envelope.</returns>
    private static async Task<JsonElement> InvokeAsync(HttpClient client, string endpoint, string json, CancellationToken token)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(new Uri(endpoint), content, token);
        _ = response.EnsureSuccessStatusCode();
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        return result.RootElement.Clone();
    }
}
