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

/// <summary>Tests how a master updates the agents of a host. No test runs a real updater.</summary>
internal sealed class AgentUpdaterTests
{
    /// <summary>The installed version.</summary>
    private const string Old = "1.0.0";

    /// <summary>The newer version.</summary>
    private const string New = "1.1.0";

    /// <summary>The command of the updater.</summary>
    private const string Command = "fake update";

    /// <summary>The button updates the agent, which gets no work in the meantime, and says how it went.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ButtonUpdatesTheAgent()
    {
        using var folder = new TestFolder();
        new NodeStore(folder.Path).SaveSettings(CreateSettings(folder));
        var version = Old;
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = Start(folder, () => version, async () =>
        {
            await finish.Task;
            version = New;
        });
        await using var master = new TestMaster(host.Endpoint);
        await master.ReadyAsync();
        var node = new NodeViewModel(Guid.NewGuid(), master.Catalog[0] with { NewVersion = New, UpdateCommand = Command }, null, static () => { }) { Link = master.Link, HostName = "Server" };
        await Assert.That(node.News.CanUpdate).IsTrue();

        var work = node.News.UpdateAsync();
        await Assert.That(node.News.IsBusy).IsTrue();
        await Assert.That(node.News.CanUpdate).IsFalse();
        await Assert.That(node.News.Text).StartsWith("Updating ");
        await Wait.UntilAsync(() => master.Catalog[0].Problem == AgentInstallation.Updating);
        finish.SetResult();
        await work;
        await Assert.That(node.News.HasFailed).IsFalse();
        await Assert.That(node.News.Text).Contains($"was updated from {Old} to {New}");
        await Wait.UntilAsync(() => master.Catalog[0].IsUsable);
    }

    /// <summary>The user reads why an update did not work, and what to do. The agent can work again.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task FailedUpdateIsExplained()
    {
        using var folder = new TestFolder();
        new NodeStore(folder.Path).SaveSettings(CreateSettings(folder));
        await using var host = Start(folder, static () => Old, static () => Task.CompletedTask);
        await using var master = new TestMaster(host.Endpoint);
        await master.ReadyAsync();
        var agent = master.Catalog[0] with { NewVersion = New, UpdateCommand = Command };
        var node = new NodeViewModel(Guid.NewGuid(), agent, null, static () => { }) { Link = master.Link, HostName = "Server" };
        await node.News.UpdateAsync();
        await Assert.That(node.News.HasFailed).IsTrue();
        await Assert.That(node.News.Text).Contains($"still has version {Old}");
        await Assert.That(Advice.Read(node.News.Text).Command).IsEqualTo(Command);
        await Assert.That(node.News.CanUpdate).IsTrue();
        await Assert.That(node.News.Action).IsEqualTo("Try again");
        await Wait.UntilAsync(() => master.Catalog[0].IsUsable);

        // The news of a still newer version replaces the old error.
        node.Update(agent with { NewVersion = "1.2.0" });
        await Assert.That(node.News.HasFailed).IsFalse();
        await Assert.That(node.News.Text).Contains("1.2.0");
        await Assert.That(async () => await HostCalls.UpdateAgentAsync(master.Link, "nobody", CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>The owner can keep masters from updating anything.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OwnerCanForbidUpdates()
    {
        using var folder = new TestFolder();
        new NodeStore(folder.Path).SaveSettings(CreateSettings(folder) with { AllowsInstalls = false });
        var count = 0;
        await using var host = Start(folder, static () => Old, () =>
        {
            count++;
            return Task.CompletedTask;
        });
        await using var master = new TestMaster(host.Endpoint);
        await master.ReadyAsync();
        await Assert.That(async () => await HostCalls.UpdateAgentAsync(master.Link, master.Catalog[0].Id, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(count).IsEqualTo(0);
    }

    /// <summary>An agent at work is left alone, and accounts that share its program count too.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AgentAtWorkIsLeftAlone()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        var settings = CreateSettings(folder);
        store.SaveSettings(settings with { Agents = [.. settings.Agents, new() { Kind = AgentKind.Claude, Name = "Second", Path = "fake" }] });
        var owner = new OwnerSettings(store);
        IAgentDriver[] drivers = [new FakeDriver()];
        using var installer = new AgentInstaller(owner, drivers, static (_, _) => Task.CompletedTask);
        string[] held = [];
        var updater = new AgentUpdater(installer, owner, drivers, CreatePackaging(static () => Old, static () => throw new IOException("It ran.")), (ids, _) =>
        {
            held = ids;
            return false;
        });
        var id = AgentLocator.FindAll(owner.Current, drivers).Find(static agent => agent.Name == "Second")!.Id;
        await Assert.That(async () => await updater.UpdateAsync(id, CancellationToken.None)).Throws<InvalidOperationException>().WithMessageContaining("is at work");
        await Assert.That(held).Contains(id);
        await Assert.That(held.Length).IsEqualTo(owner.Current.Agents.Length);
    }

    /// <summary>Creates the settings of a host with one agent.</summary>
    /// <param name="folder">The host's folder.</param>
    /// <returns>The settings.</returns>
    private static NodeSettings CreateSettings(TestFolder folder) =>
        new() { Name = "Host", Port = 0, DefaultFolder = folder.Path, Agents = [new() { Kind = AgentKind.Claude, Name = "Agent", Path = "fake" }] };

    /// <summary>Starts a host that only pretends to update.</summary>
    /// <param name="folder">The host's folder.</param>
    /// <param name="read">Reads the version.</param>
    /// <param name="run">Is the updater.</param>
    /// <returns>The host.</returns>
    private static NodeHost Start(TestFolder folder, Func<string> read, Func<Task> run) => NodeHost.TryStart(folder.Path, [new FakeDriver()], CreatePackaging(read, run))!;

    /// <summary>Creates what pretends to update.</summary>
    /// <param name="read">Reads the version.</param>
    /// <param name="run">Is the updater.</param>
    /// <returns>The packaging.</returns>
    private static AgentPackaging CreatePackaging(Func<string> read, Func<Task> run) => new(
        static (_, _) => Task.CompletedTask,
        static (_, version, _) => Task.FromResult(version == Old ? new AgentUpdate(New, Command) { Program = "fake", Arguments = "update" } : AgentUpdate.None))
    {
        ReadVersion = (_, _) => Task.FromResult(read()),
        RunUpdate = async (_, _, _) =>
        {
            await run();
            return "Done.";
        },
    };
}
