// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Tests;

/// <summary>Tests explicit host scope, report fidelity and stale request protection.</summary>
internal sealed class ManagedSettingsViewModelTests
{
    /// <summary>Test token length.</summary>
    private const int TokenLength = 32;

    /// <summary>The selected host label.</summary>
    private const string Host = "Host · 12345678";

    /// <summary>The winning policy source.</summary>
    private const string Policy = "policy";

    /// <summary>The expected number of diagnostic sources.</summary>
    private const int DiagnosticSourceCount = 2;

    /// <summary>The request held pending to test supersession.</summary>
    private const int PendingRequestNumber = 2;

    /// <summary>Refresh keeps source order, winning values and locked metadata.</summary>
    /// <returns>The test completion.</returns>
    [Test]
    internal async Task DisplaysReportAndScopes()
    {
        var project = new ProjectInfo(Guid.NewGuid(), "Project", string.Empty, []);
        Guid requestedProject = default;
        var requestedFolder = string.Empty;
        Func<NodeEndpoint, Guid, string, CancellationToken, Task<ManagedReport>> read = (_, id, folder, _) =>
        {
            requestedProject = id;
            requestedFolder = folder;
            return Task.FromResult(new ManagedReport(true, "Ready", [new("network", "deny", Policy, true, "Required by administrator")], ["machine", "project", Policy]));
        };

        using var model = new ManagedSettingsViewModel(project, Endpoints, new() { [Host] = "C:/project" }, read) { Host = Host };
        await Assert.That(requestedProject).IsEqualTo(project.Id);
        await Assert.That(requestedFolder).IsEqualTo("C:/project");
        await Assert.That(model.Settings).HasSingleItem();
        await Assert.That(model.Settings[0].Locked).IsTrue();
        await Assert.That(model.Settings[0].Source).IsEqualTo(Policy);
        await Assert.That(model.Settings[0].Detail).IsEqualTo("Required by administrator");
        await Assert.That(model.Sources[DiagnosticSourceCount]).IsEqualTo(Policy);
        model.Machine = true;
        await Assert.That(requestedProject).IsEqualTo(Guid.Empty);
        await Assert.That(requestedFolder).IsEqualTo(string.Empty);
        await Assert.That(model.Busy).IsFalse();
    }

    /// <summary>A missing project uses machine scope and unavailable source diagnostics remain visible.</summary>
    /// <returns>The test completion.</returns>
    [Test]
    internal async Task MachineScopeAndFailureDiagnostics()
    {
        using var model = new ManagedSettingsViewModel(new(Guid.Empty, string.Empty, string.Empty, []), Endpoints, [], static (_, _, _, _) =>
            Task.FromResult(new ManagedReport(false, "Policy unavailable", [], ["machine", "policy: unavailable"]))) { Host = Host };
        await Assert.That(model.HasProject).IsFalse();
        await Assert.That(model.Machine).IsTrue();
        await Assert.That(model.Status).IsEqualTo("Policy unavailable");
        await Assert.That(model.Sources.Count).IsEqualTo(DiagnosticSourceCount);
        await Assert.That(model.Settings.Count).IsEqualTo(0);
    }

    /// <summary>A disconnected host and missing host folder never send a request.</summary>
    /// <returns>The test completion.</returns>
    [Test]
    internal async Task ValidatesOnlineHostAndProjectFolder()
    {
        var online = true;
        var calls = 0;
        using var model = new ManagedSettingsViewModel(new(Guid.NewGuid(), "Project", string.Empty, []), () => online ? Endpoints() : [], [], (_, _, _, _) =>
        {
            calls++;
            return Task.FromResult(new ManagedReport(true, "Ready", [], []));
        }) { Host = Host };
        await Assert.That(model.Status.Contains("no folder", StringComparison.Ordinal)).IsTrue();
        online = false;
        await model.RefreshAsync();
        await Assert.That(model.Status.Contains("offline", StringComparison.Ordinal)).IsTrue();
        await Assert.That(calls).IsEqualTo(0);
    }

    /// <summary>A cancelled old reply cannot replace a newer host report.</summary>
    /// <returns>The test completion.</returns>
    [Test]
    internal async Task DiscardsSupersededResponse()
    {
        var pending = new TaskCompletionSource<ManagedReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        CancellationToken firstToken = default;
        using var model = new ManagedSettingsViewModel(new(Guid.Empty, string.Empty, string.Empty, []), Endpoints, [], (_, _, _, token) =>
        {
            calls++;
            if (calls == PendingRequestNumber)
            {
                firstToken = token;
                return pending.Task;
            }

            return Task.FromResult(new ManagedReport(true, "New report", [], []));
        });
        model.Host = Host;
        var superseded = model.RefreshAsync();
        await model.RefreshAsync();
        await Assert.That(firstToken.IsCancellationRequested).IsTrue();
        pending.SetResult(new(true, "Old report", [], ["stale"]));
        await superseded;
        await Assert.That(model.Status).IsEqualTo("New report");
        await Assert.That(model.Sources.Count).IsEqualTo(0);
    }

    /// <summary>Transport failures become recoverable status and closing cancels the current read.</summary>
    /// <returns>The test completion.</returns>
    [Test]
    internal async Task HandlesTransportAndClose()
    {
        using var failed = new ManagedSettingsViewModel(new(Guid.Empty, string.Empty, string.Empty, []), Endpoints, [], static (_, _, _, _) =>
            throw new IOException("Connection lost")) { Host = Host };
        await Assert.That(failed.Status).IsEqualTo("Settings unavailable: Connection lost\nCheck the connection and choose Refresh to retry.");
        await Assert.That(failed.Busy).IsFalse();
        CancellationToken active = default;
        var pending = new TaskCompletionSource<ManagedReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closingCalls = 0;
        var closing = new ManagedSettingsViewModel(new(Guid.Empty, string.Empty, string.Empty, []), Endpoints, [], (_, _, _, token) =>
        {
            closingCalls++;
            active = token;
            return closingCalls == 1 ? Task.FromResult(new ManagedReport(true, "Initial report", [], [])) : pending.Task;
        }) { Host = Host };
        var closingRead = closing.RefreshAsync();
        closing.Dispose();
        await Assert.That(active.IsCancellationRequested).IsTrue();
        pending.SetResult(new(true, "Closed report", [], []));
        await closingRead;
    }

    /// <summary>Creates a deterministic paired host endpoint without opening a connection.</summary>
    /// <returns>The online endpoint map.</returns>
    private static Dictionary<string, NodeEndpoint> Endpoints() =>
        new() { [Host] = new(["127.0.0.1"], 1, "fingerprint", System.Security.Cryptography.RandomNumberGenerator.GetHexString(TokenLength)) };
}
