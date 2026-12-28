// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks explicit cross-root context authorization and its lifetime.</summary>
internal sealed class GroupReferenceTests
{
    /// <summary>A root reference preserves selection, labels its root and expires with saved membership.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task AttachmentIsExplicitAndMembershipIsRechecked() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var host = node.Settings.Id;
        var target = new ProjectInfo(Guid.NewGuid(), "Target", string.Empty, [new(host, folder.Path)]);
        var source = new ProjectInfo(Guid.NewGuid(), "Source", string.Empty, [new(host, node.Folder)]);
        var store = new MasterStore(folder.Path);
        store.Save(new() { Projects = [target, source], ProjectId = target.Id });
        var groups = new ProjectGroupStore(folder.Path);
        var group = new ProjectGroup(Guid.NewGuid(), "Roots", [target.Id, source.Id], string.Empty);
        groups.Save(group);
        var local = new LocalNode(null, node.Folder, host, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        main.Projects.Selected.Place = new(host, node.Settings.Name, folder.Path);
        var selected = main.Projects.Selected;
        var reference = ProjectReference.Create(new(host, node.Settings.Name, node.Folder), "same.cs", "reviewed", 1, 1);
        main.AttachGroupReference(group.Id, source.Id, reference);
        await Assert.That(main.Projects.Selected).IsSameReferenceAs(selected);
        await Assert.That(main.Composer.References).HasSingleItem();
        var attached = main.Composer.References[0];
        await Assert.That(attached.Label).Contains(source.Id.ToString());
        await Assert.That(attached.Preview).Contains(source.Name);
        await Assert.That(attached.Preview).DoesNotContain(node.Folder);
        await Assert.That(attached.Preview).DoesNotContain(node.Settings.Name);
        await Assert.That(attached.Place.Path).IsEqualTo(node.Folder);
        await Assert.That(main.ValidateGroupReference(attached).Info.Id).IsEqualTo(source.Id);
        groups.Remove(group.Id);
        await Assert.That(() => main.ValidateGroupReference(attached)).Throws<IOException>();
        await Assert.That(() => main.AttachGroupReference(group.Id, source.Id, reference)).Throws<IOException>();
        groups.Save(group);
        var forged = reference with { Place = reference.Place with { Path = $"{node.Folder}-other" } };
        await Assert.That(() => main.AttachGroupReference(group.Id, source.Id, forged)).Throws<IOException>();
        forged = reference with { Place = reference.Place with { HostId = Guid.NewGuid() } };
        await Assert.That(() => main.AttachGroupReference(group.Id, source.Id, forged)).Throws<IOException>();
        _ = main.Projects.Items.Remove(main.Projects.Find(source.Id));
        await Assert.That(() => main.ValidateGroupReference(attached)).Throws<IOException>();
    });
}
