// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises native editor transport, identity checks and the normal task pipeline.</summary>
[NotInParallel]
internal sealed class EditorBridgeTests
{
    /// <summary>A secret used only by isolated transport tests.</summary>
    private const string Token = "local-test-token-with-at-least-32-characters";

    /// <summary>The source reference.</summary>
    private const string SourcePath = "source.cs";

    /// <summary>The unsaved selected text.</summary>
    private const string SelectedText = "only selected text";

    /// <summary>The project catalog route.</summary>
    private const string CatalogRoute = "/catalog";

    /// <summary>The context submission route.</summary>
    private const string ContextRoute = "/context";

    /// <summary>The protocol media type.</summary>
    private const string JsonMediaType = "application/json";

    /// <summary>The selected and changed source line.</summary>
    private const int SourceLine = 3;

    /// <summary>The first rejected HTTP body length.</summary>
    private const int OversizedBody = 786_433;

    /// <summary>The transport deadline.</summary>
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    /// <summary>The isolated test transport, shared across calls without using a proxy.</summary>
    private static HttpClient? _http;

    /// <summary>Creates the shared transport for the class lifetime.</summary>
    [Before(HookType.Class)]
    public static void Setup() => _http = new(new HttpClientHandler { UseProxy = false, CheckCertificateRevocationList = true }) { Timeout = _timeout };

    /// <summary>Releases the transport after all isolated editor tests.</summary>
    [After(HookType.Class)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Cleanup()
    {
        if (_http is not null)
        {
            _http.Dispose();
        }
    }

    /// <summary>Credentials are removed before any child process can inherit them.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ConsumesCredentialsBeforeChildrenStart()
    {
        var previousToken = Environment.GetEnvironmentVariable(EditorBridgeSettings.TokenVariable);
        var previousPort = Environment.GetEnvironmentVariable(EditorBridgeSettings.PortVariable);
        try
        {
            Environment.SetEnvironmentVariable(EditorBridgeSettings.TokenVariable, Token);
            Environment.SetEnvironmentVariable(EditorBridgeSettings.PortVariable, EditorBridge.DefaultPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var settings = EditorBridgeSettings.TakeEnvironment();
            await Assert.That(settings!.Token).IsEqualTo(Token);
            await Assert.That(settings.Port).IsEqualTo(EditorBridge.DefaultPort);
            await Assert.That(Environment.GetEnvironmentVariable(EditorBridgeSettings.TokenVariable)).IsNull();
            await Assert.That(Environment.GetEnvironmentVariable(EditorBridgeSettings.PortVariable)).IsNull();
            await Assert.That(EditorBridgeSettings.TakeEnvironment()).IsNull();
        }
        finally
        {
            Environment.SetEnvironmentVariable(EditorBridgeSettings.TokenVariable, previousToken);
            Environment.SetEnvironmentVariable(EditorBridgeSettings.PortVariable, previousPort);
        }
    }

    /// <summary>Transport requires native-client authentication and validates every snapshot before dispatch.</summary>
    /// <returns>The test.</returns>
    /// <exception cref="InvalidOperationException">The class transport was not initialized.</exception>
    [Test]
    internal async Task AuthenticatedTransportAndFailures()
    {
        using var port = new TcpListener(IPAddress.Loopback, 0);
        port.Start();
        var number = ((IPEndPoint)port.LocalEndpoint).Port;
        port.Stop();
        var sent = 0;
        var id = Guid.NewGuid();
        var source = Sample(Path.GetTempPath());
        await using var bridge = new EditorBridge(
            number,
            Token,
            () => Task.FromResult(new EditorCatalog([new(source.ProjectId, source.HostId, "project", source.Root)], [])),
            context =>
            {
                sent++;
                return Task.FromResult(id);
            },
            static task => Task.FromResult(new EditorProgress(task, "Finished", false, [new(SourcePath, SourceLine)])));
        var client = _http ?? throw new InvalidOperationException("The class transport was not initialized.");
        var root = new Uri($"http://127.0.0.1:{number}");
        client.DefaultRequestHeaders.Authorization = null;
        using var denied = await client.GetAsync(new Uri(root, CatalogRoute));
        await Assert.That(denied.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        client.DefaultRequestHeaders.Authorization = new("Bearer", Token);
        client.DefaultRequestHeaders.Add("Origin", "https://example.invalid");
        using var origin = await client.GetAsync(new Uri(root, CatalogRoute));
        await Assert.That(origin.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        _ = client.DefaultRequestHeaders.Remove("Origin");
        var catalog = await client.GetStringAsync(new Uri(root, CatalogRoute));
        await Assert.That(catalog).Contains(source.ProjectId.ToString());
        using var invalid = await PostAsync(client, root, source with { IsTrusted = false });
        await Assert.That(invalid.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        using var malformed = await client.PostAsync(new Uri(root, ContextRoute), new StringContent("{", Encoding.UTF8, JsonMediaType));
        await Assert.That(malformed.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        using var tooLarge = await client.PostAsync(new Uri(root, ContextRoute), new StringContent(new string('x', OversizedBody), Encoding.UTF8, JsonMediaType));
        await Assert.That(tooLarge.StatusCode).IsEqualTo(HttpStatusCode.RequestEntityTooLarge);
        await Assert.That(sent).IsEqualTo(0);
        using var accepted = await PostAsync(client, root, source);
        await Assert.That(accepted.StatusCode).IsEqualTo(HttpStatusCode.OK);
        var reply = JsonSerializer.Deserialize(await accepted.Content.ReadAsStringAsync(), EditorJsonContext.Default.EditorReply);
        await Assert.That(reply!.TaskId).IsEqualTo(id);
        await Assert.That(sent).IsEqualTo(1);
        var progress = await client.GetStringAsync(new Uri(root, $"/progress?task={id}"));
        await Assert.That(progress).Contains("\"line\":3");
        await Assert.That(progress.EndsWith('\n')).IsTrue();
        using var missing = await client.GetAsync(new Uri(root, "/unknown"));
        await Assert.That(missing.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
    }

    /// <summary>Invalid references cannot enter the task pipeline.</summary>
    /// <param name="path">The unsafe relative path.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("../secret")]
    [Arguments(".git/config")]
    [Arguments(".GIT/config")]
    [Arguments("folder/../source.cs")]
    [Arguments("C:/outside")]
    [Arguments("folder\\source.cs")]
    internal async Task RejectsUnsafeContext(string path)
    {
        var context = Sample(Path.GetTempPath()) with { Path = path };
        await Assert.That(() => context.Validate()).Throws<InvalidOperationException>();
    }

    /// <summary>Snapshots are immutable context and preserve the exact unsaved selected text.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task BoundsAndSnapshotPreview()
    {
        var context = Sample(Path.GetTempPath());
        context.Validate();
        await Assert.That(context.Preview()).Contains("source.cs#L3 | unsaved snapshot");
        await Assert.That(context.Preview()).Contains(SelectedText);
        await Assert.That(() => (context with { Text = new('x', EditorContext.MaxSelection + 1) }).Validate()).Throws<InvalidOperationException>();
        await Assert.That(() => (context with { FirstLine = 0 }).Validate()).Throws<InvalidOperationException>();
        await Assert.That(() => (context with { HostId = Guid.Empty }).Validate()).Throws<InvalidOperationException>();
    }

    /// <summary>Real host dispatch rejects mismatches and ignored files while supporting new and continued tasks.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SendsThroughTheNormalTaskPipeline() => HeadlessApp.RunAsync(static async () =>
    {
        using var repository = await TestRepository.CreateAsync();
        repository.Write(SourcePath, "one\ntwo\nthree\n");
        _ = await repository.CommitAsync("Source file", SourcePath);
        repository.Write(SourcePath, "one\ntwo\nchanged\n");
        using var folder = new TestFolder();
        await using var node = new TestNode("Editor host");
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(new(Path.Combine(folder.Path, "master")), new(), themes, local, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        main.Projects.Finder.Open();
        main.Projects.Finder.Folder = repository.Root;
        await main.Projects.Finder.UseFolderAsync();
        var projects = main.EditorCatalog().Projects;
        await Assert.That(projects).HasSingleItem();
        var mapped = projects[0];
        var context = Sample(repository.Root) with { ProjectId = mapped.ProjectId, HostId = mapped.HostId };
        await CheckSubmissionFailuresAsync(main, context, repository, folder.Path);
        var first = await main.SendEditorAsync(context);
        await Wait.UntilAsync(() => main.Selected is { IsActive: false });
        await Assert.That(Array.Exists(node.Driver.Requests.ToArray(), static request => request.Prompt.Contains(SelectedText, StringComparison.Ordinal))).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(repository.Root, SourcePath))).IsEqualTo("one\ntwo\nchanged\n");
        var progress = await main.EditorProgressAsync(first);
        await Assert.That(progress.IsActive).IsFalse();
        await Assert.That(Array.Exists(progress.Changes, static change => change.Path == SourcePath)).IsTrue();
        await Assert.That(Array.Find(progress.Changes, static change => change.Path == SourcePath)!.Line).IsEqualTo(SourceLine);
        await Pictures.SaveAsync(window, "issue-9-task-light");
        themes.Choose(ThemeChoice.Dark);
        await Pictures.SaveAsync(window, "issue-9-task-dark");
        var second = await main.SendEditorAsync(context with { TaskId = first, Prompt = "Continue with this selection" });
        await Wait.UntilAsync(() => main.Selected is { IsActive: false });
        await Assert.That(second == Guid.Empty).IsFalse();
        await Assert.That(main.Threads).HasSingleItem();
        await Assert.That(main.Threads[0].TaskIds).Contains(first);
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.None, null);
        await Assert.That(HasNamedButton(window)).IsTrue();
        window.Close();
    });

    /// <summary>Creates a bounded unsaved selection.</summary>
    /// <param name="root">The source root.</param>
    /// <returns>The editor snapshot.</returns>
    private static EditorContext Sample(string root) => new(Guid.NewGuid(), Guid.NewGuid(), root, SourcePath, SourceLine, SelectedText, "Review this selection", Guid.Empty, true, true);

    /// <summary>Checks that keyboard navigation has named native controls available.</summary>
    /// <param name="window">The receiving view.</param>
    /// <returns>Whether it contains a named button.</returns>
    private static bool HasNamedButton(Window window)
    {
        foreach (var item in window.GetVisualDescendants())
        {
            if (item is Button button && AutomationProperties.GetName(button) is { Length: > 0 })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks failures before the real task is started.</summary>
    /// <param name="main">The real master.</param>
    /// <param name="context">The matched snapshot.</param>
    /// <param name="repository">The local repository.</param>
    /// <param name="otherRoot">An unrelated folder.</param>
    /// <returns>The checks.</returns>
    private static async Task CheckSubmissionFailuresAsync(MainViewModel main, EditorContext context, TestRepository repository, string otherRoot)
    {
        await Assert.That(async () => await main.SendEditorAsync(context with { HostId = Guid.NewGuid() })).Throws<InvalidOperationException>();
        await Assert.That(async () => await main.SendEditorAsync(context with { Root = otherRoot })).Throws<InvalidOperationException>();
        await Assert.That(async () => await main.SendEditorAsync(context with { TaskId = Guid.NewGuid() })).Throws<InvalidOperationException>();
        repository.Write(".gitignore", "source.cs\n");
        await Assert.That(async () => await main.SendEditorAsync(context)).Throws<InvalidOperationException>();
        repository.Write(".gitignore", string.Empty);
        main.Composer.Prompt = "existing draft";
        await Assert.That(async () => await main.SendEditorAsync(context)).Throws<InvalidOperationException>();
        await Assert.That(main.Composer.Prompt).IsEqualTo("existing draft");
        main.Composer.Clear();
    }

    /// <summary>Sends an isolated transport request.</summary>
    /// <param name="client">The authenticated test client.</param>
    /// <param name="root">The ephemeral bridge endpoint.</param>
    /// <param name="context">The editor snapshot.</param>
    /// <returns>The HTTP response.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<HttpResponseMessage> PostAsync(HttpClient client, Uri root, EditorContext context) => client.PostAsync(
        new Uri(root, ContextRoute),
        new StringContent(JsonSerializer.Serialize(context, EditorJsonContext.Default.EditorContext), Encoding.UTF8, JsonMediaType));
}
