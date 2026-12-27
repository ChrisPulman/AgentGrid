// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks recovery review names, keyboard navigation and both themes without a desktop.</summary>
[NotInParallel]
internal sealed class TurnCheckpointUiTests
{
    /// <summary>The confirmed action's accessible name.</summary>
    private const string RestoreFiles = "Restore files";

    /// <summary>The review window width.</summary>
    private const int ReviewWidth = 720;

    /// <summary>The review window height.</summary>
    private const int ReviewHeight = 540;

    /// <summary>Recovery confirmation is readable and cancel remains the safe keyboard choice.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReviewInBothThemes() => HeadlessApp.RunAsync(static async () =>
    {
        var model = new ConfirmViewModel();
        var accepted = false;
        const string Review = "Restore read me.txt to its contents before the selected turn?\n\nExternal side effects, commits, the Git index and provider sessions are excluded.";
        model.Ask("Review turn recovery", Review, RestoreFiles, () => accepted = true);
        var view = new ConfirmView { DataContext = model };
        var window = new Window { Width = ReviewWidth, Height = ReviewHeight, Content = view, RequestedThemeVariant = ThemeVariant.Light };
        window.Show();
        window.Activate();
        Dispatcher.UIThread.RunJobs();
        var cancel = view.FindControl<Button>("CloseButton")!;
        Button? restore = null;
        foreach (var visual in view.GetVisualDescendants())
        {
            if (visual is Button { Content: RestoreFiles } button)
            {
                restore = button;
            }
        }

        await Assert.That(restore).IsNotNull();
        await Assert.That(new ButtonAutomationPeer(cancel).GetName()).IsEqualTo("Cancel");
        await Assert.That(new ButtonAutomationPeer(restore!).GetName()).IsEqualTo(RestoreFiles);
        _ = cancel.Focus();
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        await Assert.That(restore!.IsFocused).IsTrue();
        window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        _ = cancel.Focus();
        await Pictures.SaveAsync(window, "issue-6-review-light");
        window.RequestedThemeVariant = ThemeVariant.Dark;
        await Pictures.SaveAsync(window, "issue-6-review-dark");
        await Assert.That(window.ActualThemeVariant).IsEqualTo(ThemeVariant.Dark);
        new ButtonAutomationPeer(cancel).Invoke();
        await Assert.That(accepted).IsFalse();
        await Assert.That(model.IsOpen).IsFalse();
        window.Close();
    });

    /// <summary>A missing host never falls back to local files or replaces the user's draft.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task DisconnectedHostRefusesRecovery() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var store = new MasterStore(folder.Path);
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(store, store.Load(), themes, null, AvaloniaScheduler.Instance);
        var host = Guid.NewGuid();
        var project = new ProjectInfo(Guid.NewGuid(), "Project", string.Empty, [new(host, folder.Path)]);
        var summary = new RunSummary(Guid.NewGuid(), true, Guid.NewGuid(), 0, RunPhase.Completed, "Original request") { Project = project };
        var thread = new ThreadViewModel(summary, host, static (_, _) => { }, new NoQueues());
        main.Composer.Prompt = "Unrelated draft";
        var review = new CheckpointReview(main);
        await Assert.That(await review.ListAsync(thread)).IsEmpty();
        await Assert.That(main.Confirm.Title).IsEqualTo("Checkpoint host unavailable");
        await Assert.That(main.Composer.Prompt).IsEqualTo("Unrelated draft");
        await Assert.That(thread.Prompt).IsEqualTo("Original request");
    });

    /// <summary>A restarted master replays deletion even when the host has evicted the original task.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReplaysDeletionAfterMasterRestart() => HeadlessApp.RunAsync(static async () =>
    {
        using var repository = await TestRepository.CreateAsync();
        using var folder = new TestFolder();
        await using var node = new TestNode();
        var task = Guid.NewGuid();
        var backupFolder = string.Empty;
        var id = await TurnCheckpoints.BeginAsync(repository.Root, task, "private conversation", CancellationToken.None, node.Settings.Id, rememberFolder: path =>
        {
            backupFolder = path;
            CheckpointDeletion.Remember(node.Store.Folder, task, path);
        });
        var endpoint = node.Endpoint;
        SavedHost[] hosts = [new(node.Settings.Id, node.Settings.Name, endpoint.Hosts[0], node.Relay.Port, endpoint.Fingerprint, endpoint.Token)];
        var settings = new MasterSettings { Deleted = [task], Hosts = hosts };
        var store = new MasterStore(folder.Path);
        store.Save(settings);
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(store, store.Load(), themes, null, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => !File.Exists(Path.Combine(backupFolder, $"{id:N}.json")));
        await Assert.That(await TurnCheckpoints.ListAsync(repository.Root, task, CancellationToken.None, node.Settings.Id)).IsEmpty();
        await Assert.That(File.Exists(Path.Combine(repository.Root, TestRepository.FileName))).IsTrue();
    });
}
