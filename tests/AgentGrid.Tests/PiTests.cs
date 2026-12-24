// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests the Pi agent.</summary>
internal sealed class PiTests
{
    /// <summary>The agent under test.</summary>
    private static readonly AgentSpec _agent = new("id", AgentKind.Pi, "Pi", "pi", new Dictionary<string, string>());

    /// <summary>Pi publishes its models, efforts and commands.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AgentIsDescribed()
    {
        var agent = new ScriptedAgent(Answer);
        var found = await new PiDriver(agent.Start).ProbeAsync(_agent, CancellationToken.None);
        await Assert.That(found.Problem).IsEmpty();
        await Assert.That(found.Models[0].Id).IsEqualTo("lab/big");
        await Assert.That(found.Models[0].Efforts).IsEquivalentTo(["off", "high"]);
        await Assert.That(found.Skills[0].Name).IsEqualTo("fix-tests");
        await Assert.That(agent.Arguments).StartsWith("--mode rpc");
    }

    /// <summary>A run chooses the model, streams the answer and ends when Pi has nothing left to do.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RunStreams()
    {
        var agent = new ScriptedAgent(Answer);
        var sink = new RecordingSink(true);
        var request = CreateRequest(PermissionLevel.Full) with { Model = "lab/big/new", Effort = "high" };
        var outcome = await new PiDriver(agent.Start).RunAsync(_agent, request, sink, CancellationToken.None);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(sink.Answer.ToString()).IsEqualTo("Done");
        await Assert.That(sink.Activities[0]).IsEqualTo(new("bash", "ls"));
        await Assert.That(sink.SessionId).IsEqualTo("p-1");
        var model = Array.Find(agent.Received.ToArray(), static message => message.GetProperty("type").GetString() == "set_model");
        await Assert.That(model.GetProperty("provider").GetString()).IsEqualTo("lab");
        await Assert.That(model.GetProperty("modelId").GetString()).IsEqualTo("big/new");
    }

    /// <summary>Pi cannot ask, so it only runs when it may do everything or can be limited to reading.</summary>
    /// <param name="permission">The access.</param>
    /// <param name="expected">The arguments, or null when Pi is refused.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(PermissionLevel.Full, "--mode rpc")]
    [Arguments(PermissionLevel.ReadOnly, "--mode rpc --tools read,grep,find,ls --no-mcp --no-approve")]
    [Arguments(PermissionLevel.AutoEdit, null)]
    [Arguments(PermissionLevel.Supervised, null)]
    internal async Task AccessIsKept(PermissionLevel permission, string? expected)
    {
        var arguments = PiDriver.CreateArguments(CreateRequest(permission));
        await Assert.That(arguments is null ? null : string.Join(' ', arguments)).IsEqualTo(expected);
    }

    /// <summary>Creates a run.</summary>
    /// <param name="permission">The access.</param>
    /// <returns>The run.</returns>
    private static RunRequest CreateRequest(PermissionLevel permission) =>
        new(Guid.NewGuid(), "id", "Pi", string.Empty, string.Empty, permission, ".", string.Empty, "go", string.Empty, Guid.Empty, 0);

    /// <summary>Answers like Pi.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The lines.</returns>
    private static IEnumerable<string> Answer(JsonElement message)
    {
        var command = message.GetProperty("type").GetString();
        var data = command switch
        {
            "get_available_models" => """{"models":[{"id":"big","name":"Big","provider":"lab","reasoning":true}]}""",
            "get_available_thinking_levels" => """{"levels":["off","high"]}""",
            "get_commands" => """{"commands":[{"name":"fix-tests","description":"Fixes them"}]}""",
            "get_state" => """{"sessionId":"p-1"}""",
            _ => "{}",
        };
        yield return $$"""{"id":"{{message.GetProperty("id").GetString()}}","type":"response","command":"{{command}}","success":true,"data":{{data}}}""";
        if (command != "prompt")
        {
            yield break;
        }

        yield return """{"type":"message_update","assistantMessageEvent":{"type":"text_delta","delta":"Done"}}""";
        yield return """{"type":"tool_execution_start","toolCallId":"c","toolName":"bash","args":{"command":"ls"}}""";
        yield return """{"type":"message_end","message":{"role":"assistant","stopReason":"stop","usage":{"input":1,"output":2}}}""";
        yield return """{"type":"agent_settled","aborted":false}""";
    }
}
