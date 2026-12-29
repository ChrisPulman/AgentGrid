// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Teams;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Teams;
using AgentGrid.TeamsRelay;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Connects a real Master and test node through a loopback relay, replacing only Microsoft delivery.</summary>
[NotInParallel]
internal sealed class TeamsExchangeTests
{
    /// <summary>Runs a command through the HTTP relay, RPC and back to the original address.</summary>
    /// <returns>The complete exchange.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RoundTrip() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        node.Driver.Answers.Enqueue("Reviewed the sample.\n\nNo changes required.");
        using var theme = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        var project = new ProjectInfo(Guid.NewGuid(), "Alpha", string.Empty, [new(node.Settings.Id, node.Folder)]);
        store.Save(new() { Projects = [project], ProjectId = project.Id });
        await using var main = new MainViewModel(store, store.Load(), theme, new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint), AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        await ExchangeAsync(main, project.Id);
        await Assert.That(main.Threads.Count).IsEqualTo(1);
        await Assert.That(node.Driver.Requests.IsEmpty).IsFalse();
    });

    /// <summary>Exercises the real API and polling loop on a private ephemeral port.</summary>
    /// <param name="host">Master task operations.</param>
    /// <param name="project">Allowed project.</param>
    /// <returns>Verified task delivery.</returns>
    private static async Task ExchangeAsync(ITeamsHost host, Guid project)
    {
        var key = Guid.NewGuid().ToString("N");
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Teams:MasterKey"] = key;
        var mailbox = new TeamsMailbox(TimeProvider.System);
        var sink = new Sender();
        var options = new TeamsOptions(Guid.NewGuid(), Guid.NewGuid(), "local-only");
        _ = builder.Services.AddSingleton(options);
        _ = builder.Services.AddSingleton(mailbox);
        _ = builder.Services.AddSingleton<ITeamsSender>(sink);
        await using var app = builder.Build();
        TeamsMasterApi.Map(app);
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        string[] addresses = [.. app.Urls];
        await Assert.That(addresses).HasSingleItem();
        var address = new Uri(addresses[0]);
        var user = Guid.NewGuid();
        var tenant = options.TenantId;
        using var setup = new TeamsViewModel(host);
        using var reply = await new TeamsTransport(address, key).PostAsync("master/setup", null, CancellationToken.None);
        await setup.ReadSetupAsync(reply);
        await Assert.That(setup.BotId).IsEqualTo(options.AppId.ToString());
        await Assert.That(setup.Tenant).IsEqualTo(tenant.ToString());
        await Assert.That(setup.Connected).IsFalse();
        var connected = false;
        using var connection = new TeamsConnection(host, text => connected = text.StartsWith("Connected", StringComparison.Ordinal));
        using var lifetime = new CancellationTokenSource(Wait.Patience);
        var router = new TeamsRouter(host, tenant, [new(user, project, true, true, false, true, false, false)]);
        var run = connection.RunAsync(new(address, key), router, lifetime.Token);
        try
        {
            await Wait.UntilAsync(() => connected);
            var source = new TeamsAddress("https://smba.trafficmanager.net/emea/", "dm", "task", "bot");
            var message = new TeamsInbound("select", tenant, user, source.Conversation, string.Empty, false, "use Alpha");
            await Assert.That(mailbox.TryPost(message, source with { Activity = message.Id })).IsTrue();
            var start = message with { Id = source.Activity, Text = "start Inspect the sample" };
            await Assert.That(mailbox.TryPost(start, source)).IsTrue();
            await Assert.That(mailbox.TryPost(start, source)).IsTrue();
            await Wait.UntilAsync(() => Array.Exists(sink.Sent.ToArray(), item => item.Address == source && item.Reply.Text.Contains("Task submitted", StringComparison.Ordinal)));
            await Wait.UntilAsync(() => Array.Exists(sink.Sent.ToArray(), item => item.Address == source && item.Reply.Text.Contains("No changes required.", StringComparison.Ordinal)));
            var result = Array.Find(sink.Sent.ToArray(), static item => item.Reply.Text.Contains("No changes required.", StringComparison.Ordinal));
            await Assert.That(result.Reply.Text).Contains("Reviewed the sample.");
            await Assert.That(result.Reply.Text).DoesNotContain("Inspect the sample");
        }
        finally
        {
            await lifetime.CancelAsync();
            await run;
            await app.StopAsync();
        }
    }

    /// <summary>Captures the final Connector boundary without external communication.</summary>
    private sealed class Sender : ITeamsSender
    {
        /// <summary>Gets delivered responses.</summary>
        internal System.Collections.Concurrent.ConcurrentQueue<(TeamsAddress Address, TeamsReply Reply)> Sent { get; } = new();

        /// <inheritdoc/>
        public Task SendAsync(TeamsAddress address, TeamsReply reply, CancellationToken token)
        {
            Sent.Enqueue((address, reply));
            return Task.CompletedTask;
        }
    }
}
