// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Updates;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;
using AgentGrid.Engine.Updates;
using AgentGrid.Tests.Fakes;
using ReactiveUI.Primitives;

namespace AgentGrid.Tests;

/// <summary>Tests how a master updates a host.</summary>
internal sealed class UpdateTests
{
    /// <summary>A second version.</summary>
    private const string Next = "99.2.0";

    /// <summary>What is wrong with a version.</summary>
    private const string Problem = "It does not start.";

    /// <summary>How long to watch that nothing happens. The host looks once a second what there is to do.</summary>
    private static readonly TimeSpan _while = TimeSpan.FromSeconds(3);

    /// <summary>A master sends the files, the host replaces its programs and keeps its settings, and the new version proves itself.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MasterUpdatesAHost()
    {
        await using var node = new UpdatableNode();
        await using var master = new TestMaster(node.Remote);
        await master.ReadyAsync();

        var answer = await node.SendAsync(master);
        await Assert.That(answer.State).IsEqualTo(UpdateState.Checking);
        await Assert.That(node.Sent.Count).IsEqualTo(TestPrograms.Names.Length);
        await node.Host.RunUntilAsync(CancellationToken.None);
        await Assert.That(node.Programs.IsOld()).IsTrue();
        await Wait.UntilAsync(() => master.Update.State == UpdateState.Installing);
        await node.StopAsync();

        await Assert.That(node.Programs.IsNew()).IsTrue();
        await Assert.That(node.Load().Id).IsEqualTo(node.Settings.Id);
        await Assert.That(node.Load().Limits).IsEqualTo(node.Settings.Limits);
        await Assert.That(await node.Programs.Open().BeginAsync()).IsEqualTo(ProgramStart.Trial);
    }

    /// <summary>The host waits for its agents, unless the master does not want that.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HostWaitsForItsAgents()
    {
        await using var node = new UpdatableNode();
        await using var master = new TestMaster(node.Remote);
        await master.ReadyAsync();
        var run = master.Start(FakeDriver.WaitPrompt);
        await master.ReachAsync(run, RunPhase.Running);

        _ = await node.SendAsync(master);
        await Wait.UntilAsync(() => master.Update.State == UpdateState.Waiting);
        await Assert.That(master.Update.Version).IsEqualTo(TestPublisher.Newer);
        await Assert.That(node.Host.Replaced.IsCompleted).IsFalse();

        _ = await UpdateSender.OfferAsync(master.Link, new(UpdateWish.Now, []), CancellationToken.None);
        await node.Host.RunUntilAsync(CancellationToken.None);
        await node.StopAsync();
        await Assert.That(node.Programs.IsNew()).IsTrue();
        await Assert.That(master.Observer.GetPhase(run)).IsEqualTo(RunPhase.Failed);
    }

    /// <summary>The program does not start again while its user works in its window.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HostWaitsForItsUser()
    {
        await using var node = new UpdatableNode { CanRestart = false };
        await using var master = new TestMaster(node.Remote);
        await master.ReadyAsync();
        _ = await node.SendAsync(master);
        await Wait.UntilAsync(() => master.Update.State == UpdateState.Waiting);

        // Agents still start in the meantime.
        var run = master.Start("hello");
        await master.ReachAsync(run, RunPhase.Completed);
        await Assert.That(node.Host.Replaced.IsCompleted).IsFalse();
        node.CanRestart = true;
        await Assert.That(master.Update.State).IsEqualTo(UpdateState.Waiting);
    }

    /// <summary>When the owner wants to be asked, a master on another computer cannot agree in their place.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OwnerIsAsked()
    {
        await using var node = new UpdatableNode(UpdateChoice.Ask);
        await using var master = new TestMaster(node.Remote);
        await master.ReadyAsync();
        _ = await node.SendAsync(master, UpdateWish.Approve | UpdateWish.Now);
        await Wait.UntilAsync(() => master.Update.State == UpdateState.Asking);
        await Task.Delay(_while);
        await Assert.That(node.Host.Replaced.IsCompleted).IsFalse();

        await using var owner = new TestMaster(node.Host.Endpoint);
        await owner.ReadyAsync();
        await Assert.That(owner.Update.State).IsEqualTo(UpdateState.Asking);
        var answer = await UpdateSender.OfferAsync(owner.Link, new(UpdateWish.Approve, []), CancellationToken.None);

        // The host goes on by itself, so nobody has to ask Windows for an administrator.
        await Assert.That(answer.State).IsNotEqualTo(UpdateState.Asking);
        await node.Host.RunUntilAsync(CancellationToken.None);
        await node.StopAsync();
        await Assert.That(node.Programs.IsNew()).IsTrue();
    }

    /// <summary>A version that waits is not installed when the program is closed after its owner has forbidden it.</summary>
    /// <param name="choice">What the owner wants now.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(UpdateChoice.Never)]
    [Arguments(UpdateChoice.Ask)]
    internal async Task OwnerChangesTheirMind(UpdateChoice choice)
    {
        await using var node = new UpdatableNode { CanRestart = false };
        await using var master = new TestMaster(node.Remote);
        await master.ReadyAsync();
        _ = await node.SendAsync(master);
        await Wait.UntilAsync(() => master.Update.State == UpdateState.Waiting);

        node.Allow(choice);
        await node.StopAsync();
        await Assert.That(node.Programs.IsOld()).IsTrue();
    }

    /// <summary>A version that waits is installed when the program is closed.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ClosingInstallsWhatWaits()
    {
        await using var node = new UpdatableNode { CanRestart = false };
        await using var master = new TestMaster(node.Remote);
        await master.ReadyAsync();
        _ = await node.SendAsync(master);
        await Wait.UntilAsync(() => master.Update.State == UpdateState.Waiting);

        await node.StopAsync();
        await Assert.That(node.Programs.IsNew()).IsTrue();
    }

    /// <summary>When a newer version takes the place of the one that waits and does not work, closing the program installs neither.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task BrokenVersionIsNotInstalledLater()
    {
        await using var node = new UpdatableNode { CanRestart = false };
        await using var master = new TestMaster(node.Remote);
        await master.ReadyAsync();
        _ = await node.SendAsync(master);
        await Wait.UntilAsync(() => master.Update.State == UpdateState.Waiting);
        node.Problem = Problem;
        _ = await node.SendAsync(master, node.Publish(Next), UpdateWish.None);
        await Wait.UntilAsync(() => master.Update.State == UpdateState.Failed);

        await node.StopAsync();
        await Assert.That(node.Programs.IsOld()).IsTrue();
    }

    /// <summary>A newer version that arrives while the host gives up an older one is not lost.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task VersionArrivesDuringACheck()
    {
        const int Attempts = 3;
        await using var node = new UpdatableNode { Problem = Problem };
        await using var master = new TestMaster(node.Remote);
        await using var other = new TestMaster(node.Remote);
        await master.ReadyAsync();
        await other.ReadyAsync();
        var (checks, failures) = (0, 0);
        using var watch = master.Link.Update.Subscribe(status => failures += status.State == UpdateState.Failed ? 1 : 0);
        node.Meanwhile = async () =>
        {
            checks++;
            if (checks == Attempts)
            {
                node.Problem = string.Empty;
                _ = await node.SendAsync(other, node.Publish(Next), UpdateWish.None);
            }
        };
        for (var attempt = 1; attempt < Attempts; attempt++)
        {
            _ = await node.SendAsync(master, UpdateWish.Retry);
            await Wait.UntilAsync(() => failures == attempt);
        }

        _ = await node.SendAsync(master, UpdateWish.Retry);
        await node.Host.RunUntilAsync(CancellationToken.None);
        await Wait.UntilAsync(() => master.Update is { State: UpdateState.Installing, Version: Next });
        await node.StopAsync();
        await Assert.That(node.Programs.IsNew()).IsTrue();
    }

    /// <summary>A new version is given up when its desktop application does not start, although its node works. Another port in the settings is no reason.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task BrokenApplicationIsNoticed()
    {
        using var programs = new TestPrograms();
        programs.Stage();
        await programs.Program.SwitchAsync(TestPublisher.Newer);
        await using var node = new UpdatableNode();
        node.UsePort(node.Host.Endpoint.Port);
        var trial = Trial.RunAsync(programs.Open(), node.Home, CancellationToken.None);
        node.UsePort(1);
        Trial.BlameApp(node.Home);

        await Assert.That(async () => await trial).Throws<InvalidOperationException>().WithMessageContaining("desktop application");

        // The old version forgets that, so that the user can try the new one again.
        await Assert.That(await programs.Open().ReturnAsync("It does not work.")).IsTrue();
        await Trial.RunAsync(programs.Open(), node.Home, CancellationToken.None);
        await Assert.That(Directory.GetFiles(node.Home, "app*")).IsEmpty();
    }

    /// <summary>What somebody installs by hand while a version waits stays.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InstallationByHandStays()
    {
        const string Installed = "installed by hand";
        await using var node = new UpdatableNode { CanRestart = false };
        await using var master = new TestMaster(node.Remote);
        await master.ReadyAsync();
        _ = await node.SendAsync(master);
        await Wait.UntilAsync(() => master.Update.State == UpdateState.Waiting);

        node.Programs.Write(ProgramFolder.NodeName, Installed);
        await node.StopAsync();
        await Assert.That(node.Programs.Read(ProgramFolder.NodeName)).IsEqualTo(Installed);
        await Assert.That(node.Programs.Read(ProgramFolder.AppName)).IsEqualTo(TestPrograms.Old);
    }

    /// <summary>A host whose owner forbids updates takes no files, and neither does one that nobody can update.</summary>
    /// <param name="choice">What the owner allows.</param>
    /// <param name="route">Who can replace the programs.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(UpdateChoice.Never, UpdateRoute.InPlace)]
    [Arguments(UpdateChoice.Automatic, UpdateRoute.None)]
    internal async Task HostRefuses(UpdateChoice choice, UpdateRoute route)
    {
        await using var node = new UpdatableNode(choice, route);
        await using var master = new TestMaster(node.Remote);
        await master.ReadyAsync();

        var answer = await node.SendAsync(master, UpdateWish.Now | UpdateWish.Approve | UpdateWish.Retry);

        await Assert.That(answer.State).IsEqualTo(UpdateState.Refused);
        await Assert.That(answer.Problem).IsNotEmpty();
        await Assert.That(node.Sent).IsEmpty();
    }

    /// <summary>The files are ready for an administrator, but the host does not touch programs that belong to one.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AdministratorHasToHelp()
    {
        await using var node = new UpdatableNode(route: UpdateRoute.Owner);
        await using var master = new TestMaster(node.Host.Endpoint);
        await master.ReadyAsync();
        _ = await node.SendAsync(master, UpdateWish.Approve);

        await Wait.UntilAsync(() => master.Update.State == UpdateState.Asking);
        await Assert.That(File.Exists(Path.Combine(node.Programs.Program.NextPath, UpdatePackage.FileName))).IsTrue();
        await Assert.That(node.Programs.IsOld()).IsTrue();

        // The administrator installs it, and the host notices that.
        await node.Programs.Program.SwitchAsync(TestPublisher.Newer);
        await node.Host.RunUntilAsync(CancellationToken.None);
        await node.StopAsync();
        await Assert.That(node.Programs.IsNew()).IsTrue();
    }

    /// <summary>A version that does not work on the host never takes the place of the running one.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task BrokenVersionIsNotInstalled()
    {
        await using var node = new UpdatableNode { Problem = Problem };
        await using var master = new TestMaster(node.Remote);
        await master.ReadyAsync();
        _ = await node.SendAsync(master);
        await Wait.UntilAsync(() => master.Update.State == UpdateState.Failed);
        await Assert.That(master.Update.Problem).Contains(node.Problem);

        // The user tries it again after the reason is gone.
        node.Problem = string.Empty;
        _ = await node.SendAsync(master, UpdateWish.Retry);
        await node.Host.RunUntilAsync(CancellationToken.None);
        await node.StopAsync();
        await Assert.That(node.Programs.IsNew()).IsTrue();
    }

    /// <summary>A version of somebody else is refused before a single file is sent, and an older one is not needed.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OtherVersionsAreRefused()
    {
        await using var node = new UpdatableNode();
        await using var master = new TestMaster(node.Remote);
        await master.ReadyAsync();
        using var stranger = new TestPublisher();
        var foreign = stranger.Pack(TestPublisher.Newer, TestPrograms.Describe());

        await Assert.That(async () => await node.SendAsync(master, foreign, UpdateWish.None)).Throws<InvalidOperationException>().WithMessageContaining("not signed by the publisher");
        await Assert.That((await node.SendAsync(master, node.Publish("0.0.1"), UpdateWish.None)).State).IsEqualTo(UpdateState.None);
        await Assert.That((await node.SendAsync(master, node.Publish(ProgramVersion.Current), UpdateWish.None)).State).IsEqualTo(UpdateState.None);
        await Assert.That(node.Sent).IsEmpty();
        await Assert.That(node.Programs.IsOld()).IsTrue();
    }

    /// <summary>Two masters with different versions do not make a host go back and forth.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NewestVersionWins()
    {
        await using var node = new UpdatableNode { CanRestart = false };
        await using var master = new TestMaster(node.Remote);
        await using var other = new TestMaster(node.Remote);
        await master.ReadyAsync();
        await other.ReadyAsync();
        _ = await node.SendAsync(master, node.Publish(Next), UpdateWish.None);
        await Wait.UntilAsync(() => master.Update.State == UpdateState.Waiting);

        var answer = await node.SendAsync(other);

        await Assert.That(answer.Version).IsEqualTo(Next);
        await Assert.That(other.Update.Version).IsEqualTo(Next);
    }

    /// <summary>A master with a newer protocol can update the host, but can do nothing else with it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NewerMasterCanOnlyUpdate()
    {
        const int Calls = 2;
        await using var node = new UpdatableNode(UpdateChoice.Never);
        await using var link = await ConnectAsync(node.Remote, ProtocolLimits.Version + 1);
        await Assert.That(link.Acceptance.Protocol).IsEqualTo(ProtocolLimits.Version);
        using var ending = new CancellationTokenSource(Wait.Patience);
        var sending = link.Sender.RunAsync(ending.Token);
        link.Sender.Send(MessageKind.Call, new UpdateOffer(UpdateWish.None, node.Package.Content), static (buffer, offer) =>
        {
            buffer.WriteVarint(1);
            buffer.WriteCount((int)HostCall.OfferUpdate);
            WireCodec.WriteOffer(buffer, offer);
        });
        link.Sender.Send(MessageKind.Call, "{}", static (buffer, text) =>
        {
            buffer.WriteVarint(Calls);
            buffer.WriteCount((int)HostCall.Project);
            buffer.WriteString(text);
        });
        var replies = new Dictionary<uint, string>();
        while (replies.Count < Calls && await link.Reader.ReadAsync(ending.Token))
        {
            var kind = link.Reader.Kind;
            await Assert.That(kind is MessageKind.Update or MessageKind.Reply).IsTrue();
            if (kind == MessageKind.Reply)
            {
                Read(link.Reader.Payload, replies);
            }
        }

        await Assert.That(replies[1]).IsEmpty();
        await Assert.That(replies[Calls]).IsNotEmpty();
        await ending.CancelAsync();
        await sending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        // A caller with an older protocol has to be updated itself.
        await Assert.That(async () => await ConnectAsync(node.Remote, ProtocolLimits.Version - 1)).Throws<IOException>().WithMessageContaining("older");

        static void Read(ReadOnlySpan<byte> payload, Dictionary<uint, string> replies)
        {
            var reader = new WireReader(payload);
            replies[reader.ReadVarint()] = reader.ReadString();
        }
    }

    /// <summary>A new version is tried with a copy of the settings, and the original stays as it is.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RehearsalUsesACopy()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        store.SaveSettings(new() { Name = "Host", DefaultFolder = folder.Path, Address = NodeSettings.AnyAddress });

        await Assert.That(await Rehearsal.ServeAsync(folder.Path)).IsEqualTo(0);
        await Assert.That(store.LoadSettings().Address).IsEqualTo(NodeSettings.LoopbackAddress);
        await Assert.That(NodeHost.IsRunning(folder.Path)).IsFalse();
    }

    /// <summary>A build that is still in development never replaces itself.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DevelopmentBuildStaysAsItIs()
    {
        using var programs = new TestPrograms();
        await Assert.That(UpdateSetup.Create(programs.Program, isService: false, static () => true)).IsNull();
    }

    /// <summary>Connects as a caller with any protocol version.</summary>
    /// <param name="endpoint">The host.</param>
    /// <param name="protocol">The version.</param>
    /// <returns>The connection.</returns>
    /// <exception cref="IOException">The host refuses the caller.</exception>
    private static async Task<OpenLink> ConnectAsync(NodeEndpoint endpoint, int protocol)
    {
        var channel = await HostFinder.FindAsync(endpoint, CancellationToken.None);
        var greeting = new Greeting(protocol, IsPairing: false, endpoint.Token, "Tester", Guid.NewGuid());
        await Handshake.SendAsync(channel.Stream, MessageKind.Hello, greeting, WireCodec.WriteGreeting, CancellationToken.None);
        var (kind, payload) = await Handshake.ReadAsync(channel.Stream, CancellationToken.None);
        if (kind == MessageKind.Welcome)
        {
            return new(channel, WireCodec.ReadAcceptance(payload));
        }

        await channel.DisposeAsync();
        throw new IOException(new WireReader(payload).ReadString());
    }
}
