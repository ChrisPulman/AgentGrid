// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests how missing agents are installed. No test runs a real installer.</summary>
internal sealed class InstallTests
{
    /// <summary>The name of an agent that is missing.</summary>
    private const string Codex = "OpenAI Codex";

    /// <summary>A master sees only missing agents, the host uses its own list, and what the installer says reaches the master.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MasterInstallsWhatIsMissing()
    {
        var installed = new List<string>();
        using var folder = new TestFolder();
        new NodeStore(folder.Path).SaveSettings(CreateSettings(folder));
        await using var host = Start(folder, installed);
        await using var master = new TestMaster(host.Endpoint);
        await master.ReadyAsync();

        var offers = await HostCalls.ListOffersAsync(master.Link, CancellationToken.None);
        await Assert.That(Array.Exists(offers, static offer => offer.Kind == AgentKind.Claude)).IsFalse();
        await Assert.That(Array.Find(offers, static offer => offer.Kind == AgentKind.Codex)!.CanInstall).IsTrue();

        var answer = await HostCalls.InstallAsync(master.Link, AgentKind.Codex, CancellationToken.None);
        await Assert.That(installed).HasSingleItem().And.Contains(Codex);
        await Assert.That(answer).Contains(Codex);
        await Assert.That(async () => await HostCalls.InstallAsync(master.Link, AgentKind.Claude, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(async () => await HostCalls.InstallAsync(master.Link, AgentKind.Grok, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(installed).HasSingleItem();
    }

    /// <summary>The settings show an agent from the click until it is installed, one after the other, and why one failed.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InstallationIsShown()
    {
        using var folder = new TestFolder();
        new NodeStore(folder.Path).SaveSettings(CreateSettings(folder));
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = Start(folder, [], finish.Task);
        await using var master = new TestMaster(host.Endpoint);
        await master.ReadyAsync();
        var installed = 0;
        var list = new MissingAgentsViewModel(master.Link) { OnInstalled = () => installed++ };
        await list.ToggleAsync();
        await Assert.That(list.IsOpen).IsTrue();
        var (codex, grok) = (list.Items[IndexOf(list, AgentKind.Codex)], list.Items[IndexOf(list, AgentKind.Grok)]);

        var first = codex.InstallAsync();
        await Assert.That(codex.IsBusy).IsTrue();
        await Assert.That(codex.CanInstall).IsFalse();
        await Assert.That(codex.Detail).StartsWith("Installing for 0:0");
        var second = grok.InstallAsync();
        await Assert.That(grok.Detail).StartsWith("Waiting");

        // The list can be closed and opened again without losing sight of the installation.
        await list.ToggleAsync();
        await list.ToggleAsync();
        await Assert.That(list.Items).Contains(codex).And.Contains(grok);

        finish.SetResult();
        await first;
        await Assert.That(codex.IsInstalled).IsTrue();
        await Assert.That(codex.IsBusy).IsFalse();
        await Assert.That(codex.Detail).Contains(Codex);
        await Assert.That(list.Items).Contains(codex);
        await second;
        await Assert.That(grok.HasFailed).IsTrue();
        await Assert.That(grok.Detail).Contains("The installer failed.");
        await Assert.That(grok.CanInstall).IsTrue();
        await Assert.That(grok.Action).IsEqualTo("Try again");
        await Assert.That(installed).IsEqualTo(1);

        // What the user has not seen yet is still there when the list is opened again.
        await list.ToggleAsync();
        await Assert.That(list.IsOpen).IsFalse();
        await list.ToggleAsync();
        await Assert.That(list.Items).Contains(grok);
        await Assert.That(grok.HasFailed).IsTrue();
    }

    /// <summary>The owner can keep masters from installing anything.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OwnerCanForbidInstalling()
    {
        var installed = new List<string>();
        using var folder = new TestFolder();
        new NodeStore(folder.Path).SaveSettings(CreateSettings(folder) with { AllowsInstalls = false });
        await using var host = Start(folder, installed);
        await using var master = new TestMaster(host.Endpoint);
        await master.ReadyAsync();
        await Assert.That(async () => await HostCalls.ListOffersAsync(master.Link, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(async () => await HostCalls.InstallAsync(master.Link, AgentKind.Codex, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(installed).IsEmpty();
    }

    /// <summary>An installed agent is found at once, and the owner reads how to sign in.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NewAgentIsFound()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        store.SaveSettings(CreateSettings(folder));
        var owner = new OwnerSettings(store);
        using var installer = new AgentInstaller(owner, [new FakeDriver()], (package, reserved) =>
        {
            store.SaveSettings(owner.Current with { Agents = [.. owner.Current.Agents, new() { Kind = package.Kind, Path = "fake" }] });
            _ = owner.Reload();
            return Task.CompletedTask;
        });
        await Assert.That(await installer.InstallAsync(AgentKind.Codex, CancellationToken.None)).Contains("codex login");
        await Assert.That(async () => await installer.InstallAsync(AgentKind.Codex, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>The list has each product once, and everything it loads comes over a secure connection.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PackagesAreComplete()
    {
        var kinds = new HashSet<AgentKind>();
        foreach (var package in AgentPackages.All)
        {
            await Assert.That(kinds.Add(package.Kind)).IsTrue();
            await Assert.That(package.UnixScript).StartsWith("https://");
            await Assert.That(package.WindowsScript.Length == 0 || package.WindowsScript.StartsWith("https://", StringComparison.Ordinal)).IsTrue();
        }

        await Assert.That(kinds).Contains(AgentKind.Claude).And.Contains(AgentKind.Codex).And.Contains(AgentKind.Copilot);
    }

    /// <summary>Finds an agent in the list.</summary>
    /// <param name="list">The list.</param>
    /// <param name="kind">The agent.</param>
    /// <returns>Its place.</returns>
    private static int IndexOf(MissingAgentsViewModel list, AgentKind kind)
    {
        var index = 0;
        while (list.Items[index].Kind != kind)
        {
            index++;
        }

        return index;
    }

    /// <summary>Creates the settings of a host with one agent.</summary>
    /// <param name="folder">The host's folder.</param>
    /// <returns>The settings.</returns>
    private static NodeSettings CreateSettings(TestFolder folder) =>
        new() { Name = "Host", Port = 0, DefaultFolder = folder.Path, Agents = [new() { Kind = AgentKind.Claude, Name = "Agent", Path = "fake" }] };

    /// <summary>Starts a host that only pretends to install.</summary>
    /// <param name="folder">The host's folder.</param>
    /// <param name="installed">Receives the names of the agents. Grok fails.</param>
    /// <param name="finish">What the installer waits for.</param>
    /// <returns>The host.</returns>
    private static NodeHost Start(TestFolder folder, List<string> installed, Task? finish = null) => NodeHost.TryStart(folder.Path, [new FakeDriver()], new(async (package, _) =>
    {
        await (finish ?? Task.CompletedTask);
        if (package.Kind == AgentKind.Grok)
        {
            throw new IOException("The installer failed.");
        }

        installed.Add(package.Name);
    }))!;
}
