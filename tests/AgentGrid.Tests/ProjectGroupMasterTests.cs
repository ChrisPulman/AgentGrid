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

/// <summary>Runs a coordinated change in the Master using two Git projects and a plain folder.</summary>
internal sealed class ProjectGroupMasterTests
{
    /// <summary>The local task branch.</summary>
    private const string Branch = "feature/shared-contract";

    /// <summary>A change made before the checkpoint.</summary>
    private const string OriginalEdit = "local draft\n";

    /// <summary>Verifies routing, partial failure, single-root retry, preview and recovery.</summary>
    /// <returns>The running Master test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CoordinateProjects() => HeadlessApp.RunAsync(static async () =>
    {
        await using var profile = new PreviewFolder();
        await using var notes = new PreviewFolder();
        using var api = await TestRepository.CreateAsync();
        using var client = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var host = node.Settings.Id;
        var first = new ProjectInfo(Guid.NewGuid(), "Service", api.Remote, [new(host, api.Root)]);
        var second = new ProjectInfo(Guid.NewGuid(), "Desktop client", client.Remote, [new(host, client.Root)]);
        var plain = new ProjectInfo(Guid.NewGuid(), "Release notes", string.Empty, [new(host, notes.Path)]);
        var store = new MasterStore(profile.Path);
        store.Save(new() { Projects = [first, second, plain], ProjectId = first.Id });
        var local = new LocalNode(null, node.Folder, host, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Wait.UntilAsync(() => main.Hosts[0] is { IsOnline: true, AllowsLocalEdits: true });
            var manager = main.ManageGroups();
            var dialog = new ProjectGroupWindow(manager);
            dialog.Show(window);
            try
            {
                await AlignAsync(manager, client);
                await Pictures.SaveAsync(dialog, "project-groups");
                await ReferenceAsync(main, manager, client);
                await RecoverAsync(manager, api, client);
                await Pictures.SaveAsync(dialog, "project-recovery");
                await RouteAsync(manager, main, api, client);
            }
            finally
            {
                dialog.Close();
            }

            var reopened = main.ManageGroups();
            await Assert.That(reopened.Branch).IsEqualTo(Branch);
            reopened.Refresh();
            await Wait.UntilAsync(() => !reopened.Busy);
            await Assert.That(reopened.Roots[1].Branch).IsEqualTo(Branch);
            reopened.Roots[0].Included = false;
            reopened.Align();
            await Assert.That(reopened.Confirm.IsOpen).IsFalse();
            reopened.Roots[0].Included = true;
            await Assert.That(reopened.ReferenceSource(reopened.Roots[2]).Place.Path).IsEqualTo(notes.Path);
            reopened.Remove();
            reopened.Confirm.Accept();
            await Assert.That(main.ManageGroups().Groups).IsEmpty();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Only the failed root may run during retry.</summary>
    /// <param name="manager">The open manager.</param>
    /// <param name="client">The initially dirty repository.</param>
    /// <returns>The alignment checks.</returns>
    private static async Task AlignAsync(ProjectGroupManager manager, TestRepository client)
    {
        manager.Name = "Product release";
        manager.Branch = Branch;
        foreach (var root in manager.Roots)
        {
            root.Included = true;
        }

        manager.Save();
        await Assert.That(manager.Selected).IsNotNull().Because(manager.Status);
        var original = await File.ReadAllTextAsync(Path.Combine(client.Root, TestRepository.FileName));
        client.Write(TestRepository.FileName, OriginalEdit);
        manager.Align();
        manager.Confirm.Cancel();
        await Assert.That(await client.GitAsync("branch", "--show-current")).IsEqualTo("main");
        manager.Align();
        await AcceptAsync(manager);
        var first = manager.Roots[0];
        var second = manager.Roots[1];
        await Assert.That(first.Branch).IsEqualTo(Branch).Because(first.Status);
        await Assert.That(second.Failed).IsTrue().Because(second.Status);
        await Assert.That(manager.Roots[2].Branch).IsEqualTo("Plain folder");
        client.Write(TestRepository.FileName, original);
        manager.Retry(second);
        await Assert.That(manager.Confirm.Text).DoesNotContain(first.Path);
        await AcceptAsync(manager);
        await Assert.That(second.Branch).IsEqualTo(Branch).Because(second.Status);
    }

    /// <summary>Rechecks the actual file on a different root through the local node before sending.</summary>
    /// <param name="main">The active Master.</param>
    /// <param name="manager">The saved group.</param>
    /// <param name="client">The source project.</param>
    /// <returns>The reference checks.</returns>
    private static async Task ReferenceAsync(MainViewModel main, ProjectGroupManager manager, TestRepository client)
    {
        var source = manager.Roots[1];
        var place = manager.ReferenceSource(source).Place;
        var contents = await File.ReadAllTextAsync(Path.Combine(client.Root, TestRepository.FileName));
        manager.Attach(source, ProjectReference.Create(place, TestRepository.FileName, contents, 1, 1));
        var prompt = main.Composer.GetPrompt();
        await Assert.That(prompt).Contains(source.Name);
        await main.ValidateReferencesAsync(prompt);
        client.Write(TestRepository.FileName, OriginalEdit);
        await Assert.That(() => main.ValidateReferencesAsync(prompt)).Throws<InvalidOperationException>();
        client.Write(TestRepository.FileName, contents);
        main.Composer.References.Clear();
    }

    /// <summary>Restores only the chosen root and preserves later edits.</summary>
    /// <param name="manager">The saved group.</param>
    /// <param name="api">The initially dirty root.</param>
    /// <param name="client">The initially clean root.</param>
    /// <returns>The recovery checks.</returns>
    private static async Task RecoverAsync(ProjectGroupManager manager, TestRepository api, TestRepository client)
    {
        var first = manager.Roots[0];
        api.Write(TestRepository.FileName, OriginalEdit);
        manager.Begin();
        await AcceptAsync(manager);
        await Assert.That(first.Failed).IsFalse().Because(first.Status);
        const string changed = "updated contract\n";
        api.Write(TestRepository.FileName, changed);
        client.Write(TestRepository.FileName, changed);
        manager.Seal();
        await AcceptAsync(manager);
        await Assert.That(first.Failed).IsFalse().Because(first.Status);
        await Assert.That(first.CanRestore).IsTrue();
        manager.Restore(first);
        await Wait.UntilAsync(() => !manager.Busy);
        await Assert.That(manager.Confirm.Text).Contains(TestRepository.FileName).Because(first.Status);
        const string later = "subsequent change";
        api.Write(TestRepository.FileName, later);
        await AcceptAsync(manager);
        await Assert.That(first.Failed).IsTrue();
        var source = Path.Combine(api.Root, TestRepository.FileName);
        await Assert.That(await File.ReadAllTextAsync(source)).IsEqualTo(later);
        api.Write(TestRepository.FileName, changed);
        manager.Retry(first);
        await Wait.UntilAsync(() => !manager.Busy);
        await AcceptAsync(manager);
        await Assert.That(await File.ReadAllTextAsync(source)).IsEqualTo(OriginalEdit).Because(first.Status);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(client.Root, TestRepository.FileName))).IsEqualTo(changed);
    }

    /// <summary>Review and commit use only the explicitly opened checkout.</summary>
    /// <param name="manager">The group.</param>
    /// <param name="main">The Master.</param>
    /// <param name="api">The untouched repository.</param>
    /// <param name="client">The commit destination.</param>
    /// <returns>The commit checks.</returns>
    private static async Task RouteAsync(ProjectGroupManager manager, MainViewModel main, TestRepository api, TestRepository client)
    {
        const string revision = "rev-parse";
        const string head = "HEAD";
        var before = await api.GitAsync(revision, head);
        var oldClient = await client.GitAsync(revision, head);
        await Assert.That(manager.Open(manager.Roots[1])).IsTrue().Because(manager.Status);
        var project = main.Projects.Selected;
        await Assert.That(project.Place?.Path).IsEqualTo(client.Root);
        await Wait.UntilAsync(() => project.HasChanges);
        project.Message = "feat: update client contract";
        await Assert.That(await project.CommitAsync()).IsTrue().Because(project.Problem);
        await Assert.That(await api.GitAsync(revision, head)).IsEqualTo(before);
        await Assert.That(await client.GitAsync(revision, head)).IsNotEqualTo(oldClient);

        // Both push destinations are absent local paths. No hosted request can be created.
        const string unavailable = "client-unavailable.git";
        _ = await api.GitAsync("remote", "set-url", "--push", "origin", Path.Combine(api.Root, "service-unavailable.git"));
        _ = await client.GitAsync("remote", "set-url", "--push", "origin", Path.Combine(client.Root, unavailable));
        await Assert.That(project.Place!.Path).IsEqualTo(client.Root);
        await Assert.That(() => project.ForgeAsync(project.Place!, new(ProjectAction.ForgeList, string.Empty))).Throws<IOException>();
        await Assert.That(project.Problem).IsNotEmpty();
        await Assert.That(Directory.Exists(Path.Combine(client.Root, unavailable))).IsFalse();
    }

    /// <summary>Confirms the explicit action and waits for all selected roots.</summary>
    /// <param name="manager">The open manager.</param>
    /// <returns>The completed operation.</returns>
    private static async Task AcceptAsync(ProjectGroupManager manager)
    {
        await Assert.That(manager.Confirm.IsOpen).IsTrue().Because(manager.Status);
        manager.Confirm.Accept();
        await Wait.UntilAsync(() => !manager.Busy);
    }
}
