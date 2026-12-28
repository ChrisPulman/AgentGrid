// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Plugins;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Verifies declarative plugin edits remain explicit, unsaved and revocable.</summary>
[NotInParallel]
internal sealed class PluginEditorTests
{
    /// <summary>Fixture path component.</summary>
    private const string EnvironmentFile = ".env.DEMO";

    /// <summary>Fixture path component.</summary>
    private const string HiddenFile = ".hidden.DEMO";

    /// <summary>The case-insensitive extension fixture.</summary>
    private const string FileName = "sample.DEMO";

    /// <summary>The original document retained on disk.</summary>
    private const string Original = "original\n";

    /// <summary>The literal contribution, including characters with no executable meaning.</summary>
    private const string Snippet = "<literal>{value}</literal>\n";

    /// <summary>The isolated declarative contribution.</summary>
    private static readonly PluginManifest _manifest = new("sample.editor", "sample", "1.0.0", "Sample editor", string.Empty, string.Empty, ".demo", "Demo language", Snippet);

    /// <summary>A current matching contribution only changes the buffer on explicit action.</summary>
    /// <returns>The asynchronous UI assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task InsertsOnlyOnRequestAndRevokesImmediately() => HeadlessApp.RunAsync(static async () =>
    {
        using var profile = new TestFolder();
        using var folder = new TestFolder();
        using var runtime = new EditorRuntime();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(profile.Path);
        await using var main = new MainViewModel(store, store.Load(), themes, new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint), AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Hosts[0].IsOnline && main.Hosts[0].AllowsLocalEdits);
        var path = Path.Combine(folder.Path, FileName);
        await File.WriteAllTextAsync(path, Original);
        await using var resource = new WorkspaceResource(new("file", FileName), main.Projects.Selected, folder.Path, main.Hosts[0], static _ => { });
        resource.InsertPluginSnippet();
        await Assert.That(resource.Text).IsEmpty();
        await resource.LoadAsync();
        await Assert.That(resource.Ready).IsTrue();
        await Assert.That(resource.PluginLanguage).IsEqualTo(_manifest.Language);
        await Assert.That(resource.CanInsertPluginSnippet).IsTrue();
        await Assert.That(resource.Text).IsEqualTo(Original);
        await Assert.That(resource.Dirty).IsFalse();
        resource.InsertPluginSnippet();
        await Assert.That(resource.Text).IsEqualTo(Original + Snippet);
        await Assert.That(resource.Dirty).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(Original);
        runtime.Revoke();
        await Assert.That(resource.PluginLanguage).IsEmpty();
        await Assert.That(resource.HasPluginSnippet).IsFalse();
        resource.InsertPluginSnippet();
        await Assert.That(resource.Text).IsEqualTo(Original + Snippet);
        runtime.Activate();
        resource.Relocate("other.txt");
        await Assert.That(resource.HasPluginSnippet).IsFalse();
        resource.InsertPluginSnippet();
        await Assert.That(resource.Text).IsEqualTo(Original + Snippet);
        resource.Relocate(FileName);
        await Assert.That(resource.HasPluginSnippet).IsTrue();
        resource.Revert();
        await Assert.That(resource.Text).IsEqualTo(Original);
        await resource.CloseAsync();
        await Assert.That(resource.PluginLanguage).IsEmpty();
        await Assert.That(resource.CanInsertPluginSnippet).IsFalse();
        resource.InsertPluginSnippet();
        await Assert.That(resource.Text).IsEqualTo(Original);
        var notifications = 0;
        resource.PropertyChanged += (_, _) => notifications++;
        runtime.Revoke();
        await Assert.That(notifications).IsEqualTo(0);
    });

    /// <summary>Host restrictions and binary resource kinds keep the action from editing their buffers.</summary>
    /// <returns>The asynchronous UI assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task HonorsPermissionsAndPreviewOnlyResources() => HeadlessApp.RunAsync(static async () =>
    {
        using var profile = new TestFolder();
        using var folder = new TestFolder();
        using var runtime = new EditorRuntime();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(profile.Path);
        await using var main = new MainViewModel(store, store.Load(), themes, new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint), AvaloniaScheduler.Instance);
        var host = main.Hosts[0];
        await Wait.UntilAsync(() => host.IsOnline && host.AllowsLocalEdits);
        await File.WriteAllTextAsync(Path.Combine(folder.Path, FileName), Original);
        await using var resource = new WorkspaceResource(new("file", FileName), main.Projects.Selected, folder.Path, host, static _ => { });
        await resource.LoadAsync();
        await Assert.That(resource.Ready).IsTrue();
        host.MaxPermission = PermissionLevel.ReadOnly;
        host.ApplyLimits();
        await Wait.UntilAsync(() => !host.AllowsLocalEdits);
        await Assert.That(resource.CanInsertPluginSnippet).IsFalse();
        resource.InsertPluginSnippet();
        await Assert.That(resource.Text).IsEqualTo(Original);
        await Assert.That(resource.Dirty).IsFalse();
        var binaryManifest = _manifest with { Extension = ".png" };
        await using var binary = new WorkspaceResource(new("file", "image.png"), main.Projects.Selected, folder.Path, host, static _ => { }, () => [binaryManifest]);
        await binary.LoadAsync();
        await Assert.That(binary.PluginLanguage).IsEmpty();
        await Assert.That(binary.HasPluginSnippet).IsFalse();
        binary.InsertPluginSnippet();
        await Assert.That(binary.Text).IsEmpty();
        await using var terminal = new WorkspaceResource(new("terminal", FileName), main.Projects.Selected, folder.Path, host, static _ => { }, static () => [_manifest]);
        await Assert.That(terminal.PluginLanguage).IsEmpty();
        await Assert.That(terminal.HasPluginSnippet).IsFalse();
    });

    /// <summary>Custom formats are discoverable while all existing path and byte restrictions remain enforced.</summary>
    /// <returns>The asynchronous filesystem assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CustomFormatsRetainFilesystemPolicy() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var runtime = new EditorRuntime();
        await File.WriteAllTextAsync(Path.Combine(folder.Path, FileName), Original);
        await File.WriteAllTextAsync(Path.Combine(folder.Path, HiddenFile), Original);
        await File.WriteAllTextAsync(Path.Combine(folder.Path, EnvironmentFile), Original);
        await File.WriteAllBytesAsync(Path.Combine(folder.Path, "binary.DEMO"), [0]);
        await File.WriteAllBytesAsync(Path.Combine(folder.Path, "invalid.DEMO"), [byte.MaxValue]);
        await Assert.That(await WorkspaceFiles.SearchAsync(folder.Path, "sample", CancellationToken.None)).Contains(FileName);
        await Assert.That(await WorkspaceFiles.ListAsync(folder.Path, string.Empty, CancellationToken.None)).Contains(FileName).And.DoesNotContain(HiddenFile).And.DoesNotContain(EnvironmentFile);
        await Assert.That(async () => await WorkspaceFiles.OpenAsync(folder.Path, HiddenFile, CancellationToken.None)).Throws<IOException>();
        await Assert.That(async () => await WorkspaceFiles.OpenAsync(folder.Path, EnvironmentFile, CancellationToken.None)).Throws<IOException>();
        await Assert.That(async () => await WorkspaceFiles.OpenAsync(folder.Path, "binary.DEMO", CancellationToken.None)).Throws<IOException>();
        await Assert.That(async () => await WorkspaceFiles.OpenAsync(folder.Path, "invalid.DEMO", CancellationToken.None)).Throws<IOException>();
        var document = await WorkspaceFiles.OpenAsync(folder.Path, FileName, CancellationToken.None);
        var saved = await WorkspaceFiles.WriteAsync(folder.Path, FileName, document, Original + Snippet, (document.Encoding, "Preserve"), static () => true, CancellationToken.None);
        await Assert.That(saved.Text).IsEqualTo(Original + Snippet);
        runtime.Revoke();
        await Assert.That(await WorkspaceFiles.SearchAsync(folder.Path, "sample", CancellationToken.None)).DoesNotContain(FileName);
        await Assert.That(await WorkspaceFiles.ListAsync(folder.Path, string.Empty, CancellationToken.None)).DoesNotContain(FileName);
        await Assert.That(async () => await WorkspaceFiles.OpenAsync(folder.Path, FileName, CancellationToken.None)).Throws<IOException>();
    });

    /// <summary>Owns a temporary approved runtime snapshot and restores an empty snapshot on disposal.</summary>
    private sealed class EditorRuntime : IDisposable
    {
        /// <summary>The isolated plugin profile.</summary>
        private readonly TestFolder _folder = new();

        /// <summary>The isolated approval store.</summary>
        private readonly PluginStore _store;

        /// <summary>Initializes a new instance of the <see cref="EditorRuntime"/> class.</summary>
        internal EditorRuntime()
        {
            _store = new(_folder.Path);
            Activate();
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            Revoke();
            _folder.Dispose();
        }

        /// <summary>Publishes a reviewed custom text format from the isolated store.</summary>
        internal void Activate()
        {
            const string json = """
                {"apiVersion":1,"id":"sample.editor","author":"sample","version":"1.0.0","name":"Sample editor","extension":".demo","language":"Demo language","snippet":"<literal>{value}</literal>\n"}
                """;
            _store.Activate(new(json, _folder.Path, string.Empty));
            PluginRuntime.Refresh(_store);
        }

        /// <summary>Revokes the isolated approval and publishes the empty snapshot.</summary>
        internal void Revoke()
        {
            _store.Revoke(_manifest.Id);
            PluginRuntime.Refresh(_store);
        }
    }
}
