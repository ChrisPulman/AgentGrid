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
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Runs the local worktree manager through an isolated Master with real Git and shell commands.</summary>
internal sealed class WorktreeMasterTests
{
    /// <summary>Reviewed setup command.</summary>
    private const string Setup = "echo ready";

    /// <summary>Verifies explicit approvals, persisted templates, task routing and safe cleanup.</summary>
    /// <returns>The running Master test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task WorkspaceLifecycle() => HeadlessApp.RunAsync(static async () =>
    {
        await using var profile = new PreviewFolder();
        await using var targets = new PreviewFolder();
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        node.Store.SaveSettings(node.Settings with { Limits = node.Settings.Limits with { MaxPermission = PermissionLevel.Full } });
        await node.RestartAsync();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var project = new ProjectInfo(Guid.NewGuid(), "Development", repository.Remote, [new(node.Settings.Id, repository.Root)]);
        var store = new MasterStore(profile.Path);
        store.Save(new() { Projects = [project], ProjectId = project.Id });
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Wait.UntilAsync(() => main.FindHost(node.Settings.Id)?.AllowsWorktreeScripts == true);
            var model = main.ManageWorktrees(main.Projects.Selected);
            var dialog = new WorktreeWindow(model);
            dialog.Show(window);
            var target = Path.Combine(targets.Path, "development");
            await CreateAsync(model, target);
            await Pictures.SaveAsync(dialog, "task-worktrees");
            var limits = node.Settings.Limits with { MaxPermission = PermissionLevel.Full };
            model.RunSetup();
            main.Hosts[0].Link.SetLimits(limits with { MaxPermission = PermissionLevel.ReadOnly });
            await Wait.UntilAsync(() => !model.CanWrite);
            await AcceptAsync(model);
            await Assert.That(model.Status).Contains("writable");
            main.Hosts[0].Link.SetLimits(limits);
            await Wait.UntilAsync(() => model.CanExecute);
            model.Open();
            await Wait.UntilAsync(() => !model.Busy);
            await Assert.That(main.Projects.Selected.Info.FindFolder(node.Settings.Id)).IsEqualTo(target).Because(model.Status);
            var child = main.ManageWorktrees(main.Projects.Selected);
            await Assert.That(child.Root).IsEqualTo(repository.Root);
            await Assert.That(child.Setup).IsEqualTo(Setup);
            await ArchiveAsync(child, target);
            var imported = Path.Combine(targets.Path, "existing");
            _ = await repository.GitAsync("worktree", "add", "-b", "existing-task", imported);
            child.Target = imported;
            child.Setup = "exit 12";
            child.Import();
            await Wait.UntilAsync(() => !child.Busy);
            await Assert.That(child.Status).Contains("Imported");
            await Assert.That(child.Selected?.Target).IsEqualTo(imported);
            child.Archive();
            await AcceptAsync(child);
            await Assert.That(child.Details).Contains("finished").Because(child.Status);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Exercises preview cancellation and immutable approval snapshots.</summary>
    /// <param name="model">The worktree window model.</param>
    /// <param name="target">The new checkout.</param>
    /// <returns>The creation checks.</returns>
    private static async Task CreateAsync(WorktreeManager model, string target)
    {
        model.ProjectOverride = true;
        model.Setup = Setup;
        model.Teardown = "echo finished";
        model.Scripts = "check=echo verified";
        model.SaveOptions();
        model.Confirm.Accept();
        model.Target = target;
        model.Branch = "task/development";
        model.Create();
        await Assert.That(model.Confirm.Text).Contains(Setup);
        model.Confirm.Cancel();
        await Assert.That(Directory.Exists(target)).IsFalse();
        model.Create();
        model.Setup = "exit 9";
        await AcceptAsync(model);
        await Assert.That(model.Details).Contains("ready").Because(model.Status);
        await model.InspectAsync();
        await Assert.That(model.Status).Contains("Clean");
        model.RunScript();
        await Assert.That(model.Confirm.Text).Contains("echo verified");
        await AcceptAsync(model);
        await Assert.That(model.Details).Contains("verified").Because(model.Status);
    }

    /// <summary>Dirty archive skips teardown and physical cleanup preserves edits.</summary>
    /// <param name="model">The reopened manager.</param>
    /// <param name="target">The existing checkout.</param>
    /// <returns>The preservation checks.</returns>
    private static async Task ArchiveAsync(WorktreeManager model, string target)
    {
        var file = Path.Combine(target, TestRepository.FileName);
        var original = await File.ReadAllBytesAsync(file);
        const string edit = "pending changes";
        await File.WriteAllTextAsync(file, edit);
        model.RunTeardown();
        await AcceptAsync(model);
        await Assert.That(model.Status).Contains("local changes");
        model.Archive();
        await AcceptAsync(model);
        await Assert.That(model.Status).Contains("skipped");
        model.Remove();
        await AcceptAsync(model);
        await Assert.That(model.Removed).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo(edit);
        await File.WriteAllBytesAsync(file, original);
        model.Remove();
        await AcceptAsync(model);
        await Assert.That(model.Removed).IsTrue().Because(model.Status);
        await Assert.That(Directory.Exists(target)).IsFalse();
        model.Open();
        await AcceptAsync(model);
        await Assert.That(model.Archived).IsFalse().Because(model.Status);
        await Assert.That(File.Exists(file)).IsTrue();
    }

    /// <summary>Waits for a reviewed operation to finish.</summary>
    /// <param name="model">The active manager.</param>
    /// <returns>The operation checks.</returns>
    private static async Task AcceptAsync(WorktreeManager model)
    {
        await Assert.That(model.Confirm.IsOpen).IsTrue().Because(model.Status);
        model.Confirm.Accept();
        await Wait.UntilAsync(() => !model.Busy);
    }
}
