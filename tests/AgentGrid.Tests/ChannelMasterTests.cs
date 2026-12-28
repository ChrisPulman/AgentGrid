// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Connectors;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Runs a real review task from the Master with an isolated service transport.</summary>
internal sealed class ChannelMasterTests
{
    /// <summary>Approved issue.</summary>
    private const string Issue = "example/platform#17";

    /// <summary>Checks review gates, task scope, reply delivery, restart and disconnect.</summary>
    /// <returns>The rendered interaction.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReviewsAndReplies() => HeadlessApp.RunAsync(static async () =>
    {
        await using var profile = new PreviewFolder();
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        var host = node.Settings.Id;
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var project = new ProjectInfo(Guid.NewGuid(), "Platform", repository.Remote, [new(host, repository.Root)]);
        var store = new MasterStore(profile.Path);
        store.Save(new() { Projects = [project], ProjectId = project.Id });
        var local = new LocalNode(null, node.Folder, host, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        var owner = new MainWindow { DataContext = main };
        owner.Show();
        try
        {
            await Wait.UntilAsync(() => main.Hosts[0].IsOnline && main.Hosts[0].Nodes.Count > 0);
            main.Composer.Prompt = "Preserve the draft";
            var server = new Server();
            using var handler = new ChannelHandler(server.Answer);
            using var client = handler.CreateClient();
            await ReviewAsync(main, owner, client, server);
            await ReopenAsync(main, owner, client, server);
            await Assert.That(main.Threads.Count).IsEqualTo(1);
            await Assert.That(main.Composer.Prompt).IsEqualTo("Preserve the draft");
            var request = node.Driver.Requests.ToArray()[0];
            await Assert.That(request.Permission).IsEqualTo(PermissionLevel.ReadOnly);
            await Assert.That(request.Prompt).Contains("release health check");
            await Assert.That(request.SharedMemory).IsFalse();
        }
        finally
        {
            owner.Close();
        }
    });

    /// <summary>Selects GitHub and fetches duplicate deliveries through the adapter.</summary>
    /// <param name="window">Live connector window.</param>
    /// <returns>The active account.</returns>
    private static async Task<ChannelConnection> ConnectAsync(ChannelWindow window)
    {
        var services = window.FindControl<ListBox>("Services")!;
        services.SelectedIndex = (int)ChannelKind.GitHub;
        var account = (ChannelConnection)window.DataContext!;
        account.Target = Issue;
        account.Sender = "42";
        account.Credential = Secrets.CreateToken();
        await account.RefreshAsync();
        await Assert.That(account.Posts.Length).IsEqualTo(1);
        await Assert.That(account.Credential).IsEmpty();
        return account;
    }

    /// <summary>Checks separate task approval and reply review.</summary>
    /// <param name="main">Master.</param>
    /// <param name="owner">Owner.</param>
    /// <param name="client">Fixture client.</param>
    /// <param name="server">Delivery counter.</param>
    /// <returns>The review checks.</returns>
    private static async Task ReviewAsync(MainViewModel main, Window owner, HttpClient client, Server server)
    {
        var window = new ChannelWindow(main, client);
        window.Show(owner);
        try
        {
            var account = await ConnectAsync(window);
            account.Agent = account.Agents[0];
            account.Project = account.Projects[0];
            await Pictures.SaveAsync(window, "channels-inbox");
            account.ReviewTask();
            await Assert.That(account.Confirm.Text).Contains(Issue);
            account.Confirm.Cancel();
            await Assert.That(main.Threads).IsEmpty();
            account.ReviewTask();
            account.Confirm.Accept();
            await Assert.That(account.Linked).IsNotNull();
            await Wait.UntilAsync(() => !account.Linked!.IsActive);
            await Assert.That(account.Linked!.Main.Phase).IsEqualTo(RunPhase.Completed);
            account.DraftProgress();
            await Assert.That(account.Reply).Contains(account.Linked.StateText);
            await Pictures.SaveAsync(window, "channels-reply");
            account.ReviewReply();
            account.Confirm.Cancel();
            await Assert.That(server.Sent).IsZero();
            account.ReviewReply();
            account.Confirm.Accept();
            await Wait.UntilAsync(() => !account.Busy);
            await Assert.That(server.Sent).IsEqualTo(1);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Reopening must preserve claims but never reuse credentials.</summary>
    /// <param name="main">Master.</param>
    /// <param name="owner">Owner.</param>
    /// <param name="client">Fixture client.</param>
    /// <param name="server">Delivery counter.</param>
    /// <returns>The deduplication checks.</returns>
    private static async Task ReopenAsync(MainViewModel main, Window owner, HttpClient client, Server server)
    {
        var window = new ChannelWindow(main, client);
        window.Show(owner);
        try
        {
            var account = await ConnectAsync(window);
            await Assert.That(account.CanStart).IsFalse();
            await Assert.That(account.Linked).IsNotNull();
            account.DraftProgress();
            account.ReviewReply();
            account.Confirm.Accept();
            await Wait.UntilAsync(() => !account.Busy);
            await Assert.That(account.Status).Contains("already attempted");
            account.Reply = "Different reply";
            account.ReviewReply();
            account.Disconnect();
            account.Confirm.Accept();
            await Assert.That(account.Posts).IsEmpty();
            await Assert.That(account.Connected).IsFalse();
            await Assert.That(server.Sent).IsEqualTo(1);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Service without external effects.</summary>
    private sealed class Server
    {
        /// <summary>Repeated delivery of an approved comment.</summary>
        private const string Comment = """
            {"id":101,"body":"Can you check how the release health check behaves on timeout?","issue_url":"https://api.github.com/repos/example/platform/issues/17","user":{"id":42,"type":"User"}}
            """;

        /// <summary>Gets the number of attempted sends.</summary>
        internal int Sent { get; private set; }

        /// <summary>Returns a repeated issue comment or acknowledges a post.</summary>
        /// <param name="request">Request.</param>
        /// <returns>Fixture JSON.</returns>
        internal string Answer(HttpRequestMessage request)
        {
            if (request.Method == HttpMethod.Post)
            {
                Sent++;
                return "{}";
            }

            return $"[{Comment},{Comment}]";
        }
    }
}
