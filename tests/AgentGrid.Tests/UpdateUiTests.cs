// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Client;
using AgentGrid.Core.Updates;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Tests how the desktop application keeps the grid and itself up to date.</summary>
[NotInParallel]
internal sealed class UpdateUiTests
{
    /// <summary>The page with the computers.</summary>
    private const int HostsPage = 2;

    /// <summary>A height that shows a whole settings page.</summary>
    private const int TallWindow = 1300;

    /// <summary>A computer with an older version gets the one of this program by itself.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task OlderHostIsUpdated() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new UpdatableNode();
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        var library = Task.FromResult<UpdateLibrary?>(await CreateLibraryAsync(node, folder));
        await using var main = new MainViewModel(store, new() { Hosts = [Save(node.Remote, node.Settings.Id)] }, themes, null, AvaloniaScheduler.Instance, library);
        var update = main.Hosts[0].Update;
        try
        {
            await Wait.UntilAsync(() => update.Status.State == UpdateState.Installing);
        }
        catch (OperationCanceledException error)
        {
            throw new TimeoutException($"Automatic update stalled. Online={main.Hosts[0].IsOnline}, outdated={update.IsOutdated}, state={update.Status.State}. {update.Text}", error);
        }

        await Assert.That(main.UpdatesText).Contains(TestPublisher.Newer);

        await node.Host.RunUntilAsync(CancellationToken.None);
        await node.StopAsync();
        await Assert.That(node.Programs.IsNew()).IsTrue();
    });

    /// <summary>A signed preview never fans out to older hosts, even with automatic updates enabled.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PreviewRequiresManualRollout() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new UpdatableNode();
        using var publisher = new TestPublisher();
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(folder.Path);
        var package = publisher.Pack("99.1.0-preview.1", TestPrograms.Describe());
        var library = Task.FromResult<UpdateLibrary?>(new(package, folder.Path, folder.Path, static (_, _) => throw new InvalidOperationException()));
        var settings = new MasterSettings { Hosts = [Save(node.Remote, node.Settings.Id)] };
        await using var main = new MainViewModel(store, settings, themes, null, AvaloniaScheduler.Instance, library);
        var host = main.Hosts[0];
        await Wait.UntilAsync(() => host.Update.CanStart && host.Nodes.Count > 0);
        main.Composer.Prompt = "Retain this draft";
        main.PreviewReleases = true;
        await Assert.That(store.Load().PreviewReleases).IsTrue();
        await Assert.That(main.UpdatesText).Contains("never sent automatically");
        await Assert.That(host.Update.Status).IsEqualTo(UpdateStatus.None);
        await Assert.That(main.Composer.Prompt).IsEqualTo("Retain this draft");
        await Assert.That(node.Programs.IsOld()).IsTrue();
    });

    /// <summary>When the user wants to decide, a computer waits for a click, and says why it waits after that.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task UserDecidesWhen() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new UpdatableNode();
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        var settings = new MasterSettings { Hosts = [Save(node.Remote, node.Settings.Id)], UpdatesHosts = false };
        var library = Task.FromResult<UpdateLibrary?>(await CreateLibraryAsync(node, folder));
        await using var main = new MainViewModel(store, settings, themes, null, AvaloniaScheduler.Instance, library);
        var window = new MainWindow { DataContext = main, Height = TallWindow };
        window.Show();
        var host = main.Hosts[0];
        await Wait.UntilAsync(() => host.Update.CanStart && host.Nodes.Count == 1 && host.Nodes[0].IsReady);
        await Assert.That(host.Update.Text).Contains("is available");
        await Assert.That(host.Update.Status).IsEqualTo(UpdateStatus.None);
        main.Settings.ShowHosts();
        await Pictures.SaveAsync(window, "update-available");

        node.Driver.IsStuck = true;
        main.Composer.Prompt = "Work until you are stopped.";
        await main.SendAsync();
        await Wait.UntilAsync(() => !node.Driver.Requests.IsEmpty);
        host.Update.Start();
        await Wait.UntilAsync(() => host.Update.CanHurry);
        await Assert.That(host.Update.CanStart).IsFalse();
        await Assert.That(host.Update.Text).Contains("when no agent works");
        await Assert.That(main.Settings.Page).IsEqualTo(HostsPage);
        await Pictures.SaveAsync(window, "update-waiting");

        await host.Update.HurryAsync();
        await node.Host.RunUntilAsync(CancellationToken.None);
        window.Close();
    });

    /// <summary>A failed update is explained and can be tried again.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FailureIsShown() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new UpdatableNode { Problem = "A library is missing." };
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var library = Task.FromResult<UpdateLibrary?>(await CreateLibraryAsync(node, folder));
        await using var main = new MainViewModel(
            new(folder.Path),
            new() { Hosts = [Save(node.Remote, node.Settings.Id)] },
            themes,
            null,
            AvaloniaScheduler.Instance,
            library);
        var update = main.Hosts[0].Update;
        await Wait.UntilAsync(() => update.CanRetry);
        await Assert.That(update.Text).Contains(node.Problem);

        node.Problem = string.Empty;
        update.Retry();
        await node.Host.RunUntilAsync(CancellationToken.None);
    });

    /// <summary>A computer with an older protocol gets the version and nothing else.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task HostWithOlderProtocolIsUpdated() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new OlderNode();
        using var publisher = new TestPublisher();
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var library = new UpdateLibrary(publisher.Pack(TestPublisher.Newer, TestPrograms.Describe()), folder.Path, folder.Path, HttpFails);
        await using var main = new MainViewModel(
            new(folder.Path),
            new() { Hosts = [Save(node.Endpoint, node.Id)] },
            themes,
            null,
            AvaloniaScheduler.Instance,
            Task.FromResult<UpdateLibrary?>(library));
        var host = main.Hosts[0];
        await Wait.UntilAsync(() => host.Update.Status.State == UpdateState.Checking);

        await Assert.That(host.IsOnline).IsFalse();
        await Assert.That(host.Tone).IsEqualTo(Tone.Warning);
        await Assert.That(host.Summary).Contains("after its update");
        await Assert.That(node.Offers).HasSingleItem();
        await Assert.That(node.Received.ToArray()).DoesNotContain(static kind => kind is not (MessageKind.Call or MessageKind.Ping));
    });

    /// <summary>A computer whose answer cannot be read does not keep the others from their update.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task MalformedAnswerStopsNobody() => HeadlessApp.RunAsync(static async () =>
    {
        // The files of an earlier master did not arrive completely, so the user can start the update again.
        await using var broken = new OlderNode { IsMalformed = true, Status = new(UpdateState.Receiving, TestPublisher.Newer, string.Empty, []) };
        await using var node = new UpdatableNode();
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = await OpenAsync(broken, node, folder, themes);
        var (first, second) = (main.Hosts[0].Update, main.Hosts[1].Update);
        await Wait.UntilAsync(() => first is { CanStart: true, Status.State: UpdateState.Receiving } && second.CanStart);
        await Assert.That(first.Text).Contains("waits for the files");

        first.Start();
        second.Start();
        await Wait.UntilAsync(() => second.Status.State == UpdateState.Installing);
        await Assert.That(first.Text).Contains("was not sent");
        await Assert.That(first.CanRetry).IsTrue();
        await node.Host.RunUntilAsync(CancellationToken.None);
    });

    /// <summary>When the user turns the automatic updates off, computers that still wait for their turn keep their version, except those the user has asked for.</summary>
    /// <param name="isAsked">Whether the user has asked for the computer.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task WaitingHostsAreLeftAlone(bool isAsked) => HeadlessApp.RunAsync(async () =>
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var slow = new OlderNode { Gate = gate.Task };
        await using var node = new UpdatableNode();
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = await OpenAsync(slow, node, folder, themes);
        var (first, second) = (main.Hosts[0].Update, main.Hosts[1].Update);
        await Wait.UntilAsync(() => first.CanStart && second.CanStart);
        main.UpdatesHosts = true;
        await Wait.UntilAsync(() => !slow.Offers.IsEmpty);
        await Assert.That(second.Text).Contains("follows");
        if (isAsked)
        {
            second.Start();
        }

        main.UpdatesHosts = false;
        gate.SetResult();
        await Wait.UntilAsync(() => first.Status.State == UpdateState.Checking);
        await Wait.UntilAsync(() => isAsked ? second.Status.State == UpdateState.Installing : second.CanStart);
        await Assert.That(second.Status.State == UpdateState.None).IsNotEqualTo(isAsked);
    });

    /// <summary>The user of this computer sees that another version is ready, and starts the program again with it.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task OwnUpdateIsOffered() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new UpdatableNode(UpdateChoice.Ask);
        await using var master = new TestMaster(node.Remote);
        await master.ReadyAsync();
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var restart = new ProgramRestart(() => node.Programs.Program.IsReplaced, static () => false);
        var local = new LocalNode(node.Host, folder.Path, node.Settings.Id, "Studio PC", node.Host.Endpoint) { Startup = new FakeStartup(), Tailnet = new FakeTailnet(), Access = new FakeAccess() };
        await using var main = new MainViewModel(new(folder.Path), new(), themes, local, AvaloniaScheduler.Instance, restart: restart);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Assert.That(main.OwnUpdate.IsShown).IsFalse();
        _ = await node.SendAsync(master);
        await Wait.UntilAsync(() => main.OwnUpdate.IsShown);
        await Assert.That(main.OwnUpdate.Action).IsEqualTo("Install");
        await Assert.That(main.HasUpdate).IsTrue();
        await Pictures.SaveAsync(window, "update-own");
        main.Release.Source = ReleaseSource.Create(folder.Path);
        var center = new UpdateWindow(main);
        center.Show();
        await Assert.That(center.PreviewChannel.IsEffectivelyVisible).IsTrue();
        await Assert.That(center.PreviewChannel.IsEnabled).IsFalse();
        main.PreviewReleases = true;
        await Assert.That(main.PreviewReleases).IsFalse();
        await Pictures.SaveAsync(center, "update-install");
        center.Close();

        var watch = restart.WatchAsync(local.Replaced, local.IsEmbedded, main.OwnUpdate.Refresh, CancellationToken.None);
        await main.OwnUpdate.ContinueAsync();
        await watch;
        await node.StopAsync();
        await Assert.That(node.Programs.IsNew()).IsTrue();
        window.Close();
    });

    /// <summary>A separate local service must expose the staged install without another download.</summary>
    /// <returns>The update window and node assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ServiceInstallWhileWaiting() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new UpdatableNode { CanRestart = false };
        await using var master = new TestMaster(node.Remote);
        await master.ReadyAsync();
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var local = new LocalNode(null, folder.Path, node.Settings.Id, "Studio PC", node.Host.Endpoint) { Startup = new FakeStartup(), Tailnet = new FakeTailnet(), Access = new FakeAccess() };
        await using var main = new MainViewModel(new(folder.Path), new(), themes, local, AvaloniaScheduler.Instance);
        var center = new UpdateWindow(main);
        center.Show();
        try
        {
            _ = await node.SendAsync(master);
            await Wait.UntilAsync(() => main.OwnUpdate.IsShown);
            await Assert.That(main.OwnUpdate.Action).IsEqualTo("Install now");
            await Assert.That(center.ContinueUpdate.IsEffectivelyVisible).IsTrue();
            await Assert.That(center.ContinueUpdate.IsEnabled).IsTrue();
            await Pictures.SaveAsync(center, "update-service");
            await main.OwnUpdate.ContinueAsync();
            await Wait.UntilAsync(() => master.Update.State == UpdateState.Installing);
            await node.StopAsync();
            await Assert.That(node.Programs.IsNew()).IsTrue();
        }
        finally
        {
            center.Close();
        }
    });

    /// <summary>A disconnected install reports the failed request in the update center and keeps retry available.</summary>
    /// <returns>The recovery assertions.</returns>
    [Test]
    internal async Task DisconnectedInstallExplainsRetry()
    {
        await using var node = new TestNode();
        await using var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var link = new NodeLink(node.Endpoint, new RecordingObserver(), TimeProvider.System);
        using var host = new HostUpdateViewModel(link, static (_, _) => { });
        var restart = new ProgramRestart(static () => false, static () => false);
        var update = new OwnUpdateViewModel(host, local, restart);
        host.ShowStatus(new(UpdateState.Asking, TestPublisher.Newer, string.Empty, []));
        update.Refresh();
        var ready = update.Text;
        await update.ContinueAsync();
        await Assert.That(update.Text).IsNotEqualTo(ready);
        await Assert.That(update.Heading).IsEqualTo("Update request failed");
        await Assert.That(update.Text).Contains(host.Text);
        await Assert.That(update.IsShown).IsTrue();
        await Assert.That(update.IsReady).IsTrue();
        await Assert.That(restart.IsAsked).IsFalse();
    }

    /// <summary>When somebody has installed another version, the program waits until nobody uses it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReplacedProgramWaitsForItsUser()
    {
        var time = new ManualTime();
        var presence = new Presence(time);
        var restart = new ProgramRestart(static () => true, () => presence.IsAway);
        var seen = 0;
        var watch = restart.WatchAsync(Task.Delay(Timeout.Infinite), isEmbedded: false, () => seen++, CancellationToken.None);
        await Wait.UntilAsync(() => seen == 1);
        time.Advance(TimeSpan.FromMinutes(HostsPage));
        presence.Touch();
        time.Advance(TimeSpan.FromMinutes(HostsPage));
        await Assert.That(presence.IsAway).IsFalse();
        await Assert.That(watch.IsCompleted).IsFalse();

        time.Advance(TimeSpan.FromHours(1));
        presence.HasDraft = static () => true;
        await Assert.That(presence.IsAway).IsFalse();
        presence.HasDraft = static () => false;
        await watch;
        await Assert.That(seen).IsEqualTo(1);
    }

    /// <summary>After a click the program says that it starts again, because that can take a moment.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RestartIsAnnounced()
    {
        var restart = new ProgramRestart(static () => true, static () => false);
        var update = new OwnUpdateViewModel(null, null, restart);
        update.Refresh();
        await Assert.That(update.Text).Contains("Another version");
        await Assert.That(update.IsReady).IsTrue();

        await update.ContinueAsync();
        await Assert.That(restart.Requested.IsCompleted).IsTrue();
        await Assert.That(update.IsReady).IsFalse();
        await Assert.That(update.Text).Contains("starts again");
    }

    /// <summary>A user who comes back keeps the window, unless they have asked for the other version. What they begin after that is not lost either.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task WindowStaysForItsUser()
    {
        var time = new ManualTime();
        var presence = new Presence(time);
        var restart = new ProgramRestart(static () => true, static () => true);
        time.Advance(TimeSpan.FromHours(1));
        restart.Request();
        await Assert.That(restart.CanStop(presence)).IsTrue();
        presence.Touch();
        await Assert.That(restart.CanStop(presence)).IsFalse();

        restart.Ask();
        await Assert.That(restart.CanStop(presence)).IsTrue();
        presence.HasDraft = static () => true;
        await Assert.That(restart.CanStop(presence)).IsFalse();

        // Here the prompt was there before the click.
        var other = new ProgramRestart(static () => true, static () => true);
        other.Ask();
        await Assert.That(other.CanStop(presence)).IsTrue();
    }

    /// <summary>A computer whose owner does not want updates is asked again later, but not after it has left the grid.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RefusalIsNotFinal() => HeadlessApp.RunAsync(static async () =>
    {
        await using var other = new OlderNode();
        await using var node = new UpdatableNode(UpdateChoice.Never);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = await OpenAsync(other, node, folder, themes);
        var library = await CreateLibraryAsync(node, folder);
        var host = main.Hosts[1];
        await Wait.UntilAsync(() => host.Update.IsOutdated);
        await Assert.That(await host.Update.SendAsync(library, UpdateWish.None, CancellationToken.None)).IsFalse();
        await Assert.That(host.Update.Status.State).IsEqualTo(UpdateState.Refused);

        host.Remove();
        await Wait.UntilAsync(() => main.Hosts.Count == 1);
        await Assert.That(await host.Update.SendAsync(library, UpdateWish.None, CancellationToken.None)).IsTrue();
    });

    /// <summary>Settings from before there were updates keep the grid up to date as well.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OldSettingsAllowUpdates()
    {
        using var folder = new TestFolder();
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "master.json"), "{ \"Theme\": \"Dark\" }");
        var settings = new MasterStore(folder.Path).Load();
        await Assert.That(settings.Theme).IsEqualTo(ThemeChoice.Dark);
        await Assert.That(settings.UpdatesHosts).IsTrue();
    }

    /// <summary>Opens a master with two computers that it does not update by itself.</summary>
    /// <param name="first">The first computer.</param>
    /// <param name="second">The second one.</param>
    /// <param name="folder">The folder for the master.</param>
    /// <param name="themes">The theme.</param>
    /// <returns>The master.</returns>
    private static async Task<MainViewModel> OpenAsync(OlderNode first, UpdatableNode second, TestFolder folder, ThemeService themes)
    {
        var settings = new MasterSettings { Hosts = [Save(first.Endpoint, first.Id), Save(second.Remote, second.Settings.Id)], UpdatesHosts = false };
        var library = Task.FromResult<UpdateLibrary?>(await CreateLibraryAsync(second, folder));
        return new(new(folder.Path), settings, themes, null, AvaloniaScheduler.Instance, library);
    }

    /// <summary>Describes a paired computer.</summary>
    /// <param name="endpoint">How to reach it.</param>
    /// <param name="id">Who it is.</param>
    /// <returns>What a master remembers.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static SavedHost Save(NodeEndpoint endpoint, Guid id) => new(id, "Build server", endpoint.Hosts[0], endpoint.Port, endpoint.Fingerprint, endpoint.Token);

    /// <summary>Has the files of the next version.</summary>
    /// <param name="node">Knows the version.</param>
    /// <param name="folder">Where to put them.</param>
    /// <returns>The files.</returns>
    private static async Task<UpdateLibrary> CreateLibraryAsync(UpdatableNode node, TestFolder folder)
    {
        foreach (var name in TestPrograms.Names)
        {
            await File.WriteAllTextAsync(Path.Combine(folder.Path, name), TestPrograms.New);
        }

        return new(node.Package, folder.Path, folder.Path, HttpFails);
    }

    /// <summary>Plays a computer that cannot reach the release.</summary>
    /// <param name="address">What to load.</param>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>Always a failure.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<Stream> HttpFails(Uri address, CancellationToken cancellationToken) => Task.FromException<Stream>(new HttpRequestException(address.Host));
}
