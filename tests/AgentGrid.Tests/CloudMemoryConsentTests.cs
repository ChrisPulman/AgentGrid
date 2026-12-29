// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Runs;

namespace AgentGrid.Tests;

/// <summary>Checks cloud export consent before a provider or memory channel is used.</summary>
internal sealed class CloudMemoryConsentTests
{
    /// <summary>Rejects cloud starts and resumes before launching or requesting memory.</summary>
    /// <param name="copilot">Whether to use the Copilot cloud driver instead of Codex.</param>
    /// <param name="resume">Whether the request continues an existing conversation.</param>
    /// <returns>The assertion task.</returns>
    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    internal async Task CloudMemoryWithoutConsentRejectsStartAndResume(bool copilot, bool resume)
    {
        var launches = 0;
        InvalidOperationException Unexpected()
        {
            launches++;
            return new("Unexpected launch.");
        }

        IAgentDriver driver = copilot
            ? new CopilotCloudDriver((_, _, _, _, _) => throw Unexpected())
            : new CodexCloudDriver((_, _, _) => throw Unexpected());
        var agent = new AgentSpec("id", copilot ? AgentKind.Copilot : AgentKind.Codex, "cloud", "fake", new Dictionary<string, string>()) { Cloud = "environment" };
        var session = resume ? "session" : string.Empty;
        var request = new RunRequest(Guid.NewGuid(), "id", "cloud", string.Empty, string.Empty, PermissionLevel.AutoEdit, string.Empty, string.Empty, "task", session, Guid.NewGuid(), 0)
        {
            SharedMemory = true,
            AllowCloudMemory = false,
        };
        using var run = new RunExecution(request, TimeProvider.System);
        await using var stream = new MemoryStream();
        using var sender = new FrameSender(stream);
        run.AttachMemory("owner", sender);

        var outcome = await SharedMemoryTurn.RunAsync(driver, agent, request, run);

        await Assert.That(outcome).IsEqualTo(RunOutcome.Failure("Shared memory requires explicit cloud export permission before starting or resuming a cloud agent."));
        await Assert.That(launches).IsEqualTo(0);

        // The first private identifier is still available, and the paired channel can answer it.
        using var cancellation = new CancellationTokenSource(Fakes.Wait.Patience);
        var probe = run.MemoryCallAsync("recall", "probe", cancellation.Token);
        await Assert.That(probe.IsCompleted).IsFalse();
        await Assert.That(run.ResolveMemory("owner", sender, int.MaxValue - 1, new(true, ["answer"]))).IsTrue();
        await Assert.That(await probe).IsEqualTo("answer");
    }
}
