// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Tests imported sessions through the Master and its compiled view.</summary>
[NotInParallel]
internal sealed class SessionImportUiTests
{
    /// <summary>Native resumption sends only after review and remains bound to the original account and project.</summary>
    /// <returns>The UI test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task NativeResumeUsesOriginalAccountAndSession() => HeadlessApp.RunAsync(async () =>
    {
        await using var node = new TestNode("Original host");
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint)
        {
            LoadRegistry = RegistrySample.LoadAsync,
            Startup = new FakeStartup(),
            Tailnet = new FakeTailnet(),
            Access = new FakeAccess(),
        };
        var store = new MasterStore(folder.Path);
        await using var main = new MainViewModel(store, new(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Hosts[0].Nodes.Count > 0 && main.Hosts[0].Nodes[0].IsReady);
        var library = main.Sessions;
        library.RefreshAccounts();
        var path = Path.Combine(folder.Path, "session.jsonl");
        var session = Guid.NewGuid().ToString();
        const string transcript = """{"type":"user","sessionId":"SESSION","cwd":"FOLDER","message":{"role":"user","content":"Synthetic original request."}}""";
        await File.WriteAllTextAsync(path, transcript.Replace("SESSION", session, StringComparison.Ordinal)
            .Replace("FOLDER", JsonEncodedText.Encode(node.Folder).ToString(), StringComparison.Ordinal));
        library.Source = path;
        await library.PreviewAsync();
        library.Prompt = "Continue the synthetic task.";
        await library.ResumeAsync();
        await Assert.That(library.Status).Contains("same project");
        await Assert.That(node.Driver.Requests).IsEmpty();
        main.Projects.Open(new(Guid.NewGuid(), "Original project", string.Empty, [new(node.Settings.Id, node.Folder)]));
        await library.PreviewAsync();
        var imported = library.Selected!;
        await Assert.That(node.Driver.Requests).IsEmpty();
        library.ApprovesRetention = true;
        library.Retain();
        await Assert.That(store.Load().ImportedSessions.Length).IsEqualTo(1);
        library.Selected = imported with { HostId = Guid.NewGuid() };
        await library.ResumeAsync();
        await Assert.That(library.Status).Contains("original host");
        await Assert.That(node.Driver.Requests).IsEmpty();
        library.Selected = imported with { ProjectId = Guid.NewGuid() };
        await library.ResumeAsync();
        await Assert.That(library.Status).Contains("same project");
        await Assert.That(node.Driver.Requests).IsEmpty();
        library.Selected = imported;
        await library.ResumeAsync();
        await CheckConcurrentImportAsync(main, store, library, imported);
        await Wait.UntilAsync(() => !node.Driver.Requests.IsEmpty);
        var request = node.Driver.Requests.ToArray()[0];
        await Assert.That(request.SessionId).IsEqualTo(session);
        await Assert.That(request.WorkingDirectory).IsEqualTo(node.Folder);
        await Assert.That(request.Prompt).Contains(library.Prompt);
        await Assert.That(request.SharedMemory).IsFalse();
        await Assert.That(main.Selected).IsNotNull();
    });

    /// <summary>The preview view renders untrusted transcript text and exposes deliberate retention controls.</summary>
    /// <returns>The UI test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SessionLibraryViewShowsPreviewAndRetention() => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, "session.jsonl");
        await File.WriteAllTextAsync(path, """{"type":"user","message":{"role":"user","content":"<script>synthetic untrusted text</script>"}}""");
        var account = new NodeViewModel(Guid.NewGuid(), new("fixture", AgentKind.Claude, "Synthetic Claude account", string.Empty, string.Empty, [], default), null, static () => { })
        {
            HostName = "Preview computer",
        };
        NodeViewModel[] accounts = [];
        var model = new SessionLibraryViewModel(
            [],
            () => accounts,
            static () => Guid.Empty,
            static _ => { },
            new ManualTime(),
            static (_, _) => Task.FromResult("sent")) { Source = path };
        await Assert.That(model.HasAccounts).IsFalse();
        await Assert.That(model.CanPreview).IsFalse();
        accounts = [account];
        model.RefreshAccounts();
        await Assert.That(model.CanPreview).IsTrue();
        accounts = [];
        model.RefreshAccounts();
        await Assert.That(model.Account).IsNull();
        await Assert.That(model.CanPreview).IsFalse();
        accounts = [account];
        model.RefreshAccounts();
        await model.PreviewAsync();
        var view = new SessionLibraryView { DataContext = model };
        const int width = 800;
        const int height = 900;
        var window = new Window { Width = width, Height = height, Content = view };
        window.Show();
        await Pictures.SaveAsync(window, "session-import-preview");
        await Assert.That(model.Selected!.Text).Contains("<script>");
        await Assert.That(model.CanResume).IsFalse();
        await Assert.That(model.ApprovesRetention).IsFalse();
        await Assert.That(model.CanDelete).IsFalse();
        await Assert.That(model.IsPreview).IsTrue();
        model.ApprovesRetention = true;
        model.Retain();
        await Assert.That(model.CanDelete).IsTrue();
        await Assert.That(model.IsPreview).IsFalse();
        window.Close();
    });

    /// <summary>Verifies durable native identity and rejects simultaneous cross-project copies.</summary>
    /// <param name="main">The Master.</param>
    /// <param name="store">The private profile.</param>
    /// <param name="library">The import workflow.</param>
    /// <param name="imported">The original reviewed session.</param>
    /// <returns>The assertions.</returns>
    private static async Task CheckConcurrentImportAsync(MainViewModel main, MasterStore store, SessionLibraryViewModel library, ImportedSession imported)
    {
        var saved = store.Load().Conversations[0];
        var restored = ThreadViewModel.Restore(saved, static (_, _) => { }, new NoQueues())!;
        await Assert.That(restored.ImportKey).IsEqualTo(main.Selected!.ImportKey);
        await Assert.That(restored.ImportKey).IsNotEmpty();
        library.Selected = imported with { Id = "another-project-copy", ProjectId = Guid.NewGuid() };
        await library.ResumeAsync();
        await Assert.That(library.Status).Contains("already has a running");
    }
}
