// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises review, publication, merge consent and a scoped repair in the Master.</summary>
internal sealed class ForgeMasterTests
{
    /// <summary>The original source.</summary>
    private const string Head = "a47332aac03b49d11acd69365d40228ceb259231";

    /// <summary>The original target.</summary>
    private const string Basis = "38a6c83136a84c66b49b2eb331710dd533426431";

    /// <summary>The bottom change.</summary>
    private static readonly ForgeChange _first = new(11, "Add request tracing", "feature/tracing", "main", "https://github.com/example/platform/pull/11", Basis, false, false);

    /// <summary>The top change.</summary>
    private static readonly ForgeChange _second = new(12, "Log failed health probes", "feature/health", _first.Branch, "https://github.com/example/platform/pull/12", Head, false, false);

    /// <summary>The failing check.</summary>
    private static readonly ForgeSignal _failure = new(
        "Linux · Integration tests",
        "FAILURE",
        "HealthTests.Timeout failed. Expected 503 after a cancelled probe.",
        "https://github.com/example/platform/actions",
        true,
        false);

    /// <summary>Verifies a local review with an isolated node and scripted forge replies.</summary>
    /// <returns>The interactive checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReviewsAndPreparesTask() => HeadlessApp.RunAsync(static async () =>
    {
        await using var profile = new PreviewFolder();
        await using var node = new TestNode();
        using var repository = await TestRepository.CreateAsync();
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
            await Wait.UntilAsync(() => main.Hosts[0].IsOnline && main.Projects.Selected.Place is not null);
            var selected = main.Projects.Selected;
            var place = selected.Place!;
            var server = new Server();
            var model = new ForgeManager(server.RunAsync, prompt => ProjectView.Prepare(main, selected, place, prompt));
            var window = new ForgeWindow(model, place.Text);
            window.Show(owner);
            try
            {
                await Wait.UntilAsync(() => !model.Busy);
                await ReviewAsync(model, window, server);
                await PublishAsync(model, window, server);
                await model.RefreshAsync();
                await model.InspectAsync(_second);
                main.Composer.Prompt = "My unfinished draft";
                await model.FixAsync();
                await Assert.That(main.Composer.Prompt).IsEqualTo("My unfinished draft");
                main.Composer.Prompt = string.Empty;
                await model.FixAsync();
                await Assert.That(main.Composer.Prompt).Contains(Head).And.Contains(_failure.Detail);
                await Assert.That(main.Threads).IsEmpty();
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            owner.Close();
        }
    });

    /// <summary>Navigates a related change and confirms the selected strategy.</summary>
    /// <param name="model">Review model.</param>
    /// <param name="window">Rendered window.</param>
    /// <param name="server">Command recorder.</param>
    /// <returns>Review assertions.</returns>
    private static async Task ReviewAsync(ForgeManager model, ForgeWindow window, Server server)
    {
        await model.InspectAsync(_second);
        await Assert.That(model.Related).Contains(_first);
        await Assert.That(model.CanMerge).IsFalse();
        await Pictures.SaveAsync(window, "forge-review");
        await model.InspectAsync(_first);
        await Assert.That(model.Related).Contains(_second);
        model.Method = "squash";
        model.Apply(true);
        await Assert.That(model.Confirm.Text).Contains(_first.Head);
        model.Confirm.Cancel();
        await Assert.That(server.Write).IsNull();
        model.Apply(true);
        model.Confirm.Accept();
        await Assert.That(server.Write!.Action).IsEqualTo(ProjectAction.ForgeMerge);
        await Assert.That(server.Write.Target).IsEqualTo("squash");
        await Assert.That(model.Inspected).IsFalse();
    }

    /// <summary>Reviews edited publication details and confirms the pinned source.</summary>
    /// <param name="model">Review model.</param>
    /// <param name="window">Rendered window.</param>
    /// <param name="server">Command recorder.</param>
    /// <returns>Publication assertions.</returns>
    private static async Task PublishAsync(ForgeManager model, ForgeWindow window, Server server)
    {
        window.FindControl<TabControl>("Sections")!.SelectedIndex = 1;
        model.Basis = _first.Branch;
        await model.GenerateAsync();
        model.Title = "fix: report probe failures";
        model.Body = "## Summary\nReport timed-out probes in the service log.\n\n## Verification\nRun the health endpoint integration suite.";
        await Pictures.SaveAsync(window, "forge-publish");
        model.Publish();
        await Assert.That(model.Confirm.Text).Contains(model.Title).And.Contains(model.Body);
        model.Confirm.Accept();
        await Assert.That(server.Write!.Publication!.Head).IsEqualTo(Head);
        await Assert.That(server.Write.Publication.Title).IsEqualTo(model.Title);
        await Assert.That(server.Write.Publication.Body).IsEqualTo(model.Body);
        window.FindControl<TabControl>("Sections")!.SelectedIndex = 0;
    }

    /// <summary>Returns deterministic evidence and records confirmed writes.</summary>
    private sealed class Server
    {
        /// <summary>The forge project.</summary>
        private static readonly ForgeTarget _target = new(false, "github.com", "example/platform", "reviewer", "https://github.com/example/platform.git");

        /// <summary>Gets the last confirmed operation.</summary>
        internal ProjectCommand? Write { get; private set; }

        /// <summary>Acts as a node without contacting a remote service.</summary>
        /// <param name="command">The operation.</param>
        /// <returns>The scripted response.</returns>
        internal Task<ProjectAnswer> RunAsync(ProjectCommand command)
        {
            var answer = new ProjectAnswer { Forge = _target, Changes = [_first, _second] };
            if (command.Action is ProjectAction.ForgePublish or ProjectAction.ForgeMerge)
            {
                Write = command;
            }

            var discussion = new ForgeSignal("Health.cs · line 42", "Unresolved", "Check the cancellation path.", _second.Url, true, true);
            var review = command.Number == _second.Number
                ? new ForgeReview(_second, Basis, "Resolve the failing check and discussion before merging.", [_failure, discussion])
                : new ForgeReview(_first, Head, string.Empty, []);
            return Task.FromResult(answer with { Inspection = review, Publication = new(_second.Branch, Head, _first.Branch, Basis, _second.Title, "Generated") });
        }
    }
}
