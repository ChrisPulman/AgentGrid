// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Runs;

namespace AgentGrid.Tests;

/// <summary>Checks how the owner distinguishes observed ACP access from configured transports.</summary>
internal sealed class MemoryModesTests
{
    /// <summary>Only a matching installation on the same host inherits the latest negotiated mode.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NegotiationStaysWithTheSelectedInstallation()
    {
        const string installation = "provider";
        var host = Guid.NewGuid();
        var profile = new NodeProfile(host, installation, "Worker", string.Empty, string.Empty, default, string.Empty, string.Empty);
        var request = new RunRequest(Guid.NewGuid(), installation, profile.Name, string.Empty, string.Empty, default, string.Empty, string.Empty, string.Empty, string.Empty, Guid.NewGuid(), 0);
        request = request with { SharedMemory = true };
        var agent = new AgentInstallation(installation, AgentKind.Other, profile.Name, string.Empty, string.Empty, [], default);
        var modes = new MemoryModes();
        modes.Select(host, agent, "Dev PC");
        await Assert.That(MemoryProviderStatus.Mode(agent.Kind, false, false, modes.Find(profile)?.Native)).Contains("unconfirmed");
        modes.Observe(host, request, new(MemoryServer.Transport, MemoryServer.Native));
        await Assert.That(MemoryProviderStatus.Mode(agent.Kind, false, false, modes.Find(profile)?.Native)).Contains("HTTP MCP + mediation");
        modes.Observe(host, request, new(MemoryServer.Transport, MemoryServer.Mediated));
        modes.Observe(host, request, new("Other activity", MemoryServer.Native));
        await Assert.That(MemoryProviderStatus.Mode(agent.Kind, false, false, modes.Find(profile)?.Native)).Contains("mediation only");
        await Assert.That(modes.Find(profile with { HostId = Guid.NewGuid() })).IsNull();
        await Assert.That(modes.Find(profile with { InstallationId = "other" })).IsNull();
        await Assert.That(MemoryProviderStatus.Mode(agent.Kind, true, false, true)).IsEqualTo("cloud export disabled");
        await Assert.That(MemoryProviderStatus.Mode(AgentKind.Pi, false, false, null)).IsEqualTo("mediation");
    }
}
