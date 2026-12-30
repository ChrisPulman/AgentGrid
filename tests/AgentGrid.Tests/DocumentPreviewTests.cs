// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;
using SkiaSharp;

namespace AgentGrid.Tests;

/// <summary>Exercises native document previews and delimited edits in a running Master.</summary>
internal sealed class DocumentPreviewTests
{
    /// <summary>Connects directly to the temporary loopback preview.</summary>
    private static HttpClient _client = null!;

    /// <summary>Creates the isolated connection pool for the preview tests.</summary>
    [Before(HookType.Class)]
    public static void SetupHttp() => _client = new(new HttpClientHandler { UseProxy = false, CheckCertificateRevocationList = true });

    /// <summary>Releases loopback connections after all preview checks.</summary>
    [After(HookType.Class)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void DisposeHttp() => _client.Dispose();

    /// <summary>Exercises the Master with both delimiter types.</summary>
    /// <param name="name">The project file name.</param>
    /// <param name="separator">The chosen delimiter.</param>
    /// <returns>The workflow.</returns>
    [Test]
    [Arguments("records.csv", ";")]
    [Arguments("records.tsv", "\t")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReviewAsync(string name, string separator) => HeadlessApp.RunAsync(async () =>
    {
        await using var profile = new PreviewFolder();
        await using var folder = new PreviewFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var project = new ProjectInfo(Guid.NewGuid(), "Document review", string.Empty, [new(node.Settings.Id, folder.Path)]);
        var store = new MasterStore(profile.Path);
        store.Save(new() { Projects = [project], ProjectId = project.Id });
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Wait.UntilAsync(() => main.Hosts[0] is { IsOnline: true, AllowsLocalEdits: true });
            await EditAsync(window, main.Board, Path.Combine(folder.Path, name), separator);
            if (separator == ";")
            {
                await ReviewDocumentsAsync(window, main.Board, folder.Path);
                await OpenImageAsync(window, main.Board, folder.Path);
                await OpenMediaAsync(main.Board, folder.Path);
            }
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Rejects bad images and oversized Markdown before layout.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task RejectsInvalidDocuments()
    {
        const int length = (64 * 1024) + 1;
        await Assert.That(static () => DocumentPreview.Markdown(new('x', length))).Throws<IOException>();
        await Assert.That(static () => DocumentPreview.Decode([1])).Throws<IOException>();
    }

    /// <summary>Verifies cell editing, serialization, and refusal of concurrent updates.</summary>
    /// <param name="window">The Master.</param>
    /// <param name="board">The workspace.</param>
    /// <param name="path">The project file path.</param>
    /// <param name="separator">The original delimiter.</param>
    /// <returns>The edit checks.</returns>
    private static async Task EditAsync(MainWindow window, WorkspaceBoard board, string path, string separator)
    {
        var original = $"Project{separator}Phase\r\nAgentGrid{separator}\"Draft\"\r\n";
        await File.WriteAllTextAsync(path, original, Encoding.Unicode);
        await board.OpenFileAsync(Path.GetFileName(path));
        var file = board.Active.Selected!.Resource;
        await file.PreviewAsync();
        window.UpdateLayout();
        var cell = FindCell(window);
        await Assert.That(cell).IsNotNull();
        cell!.Text = $"Review{separator}publish";
        await Assert.That(file.Dirty).IsTrue();
        await Pictures.SaveAsync(window, "table-review");
        await file.SaveAsync();
        var expected = original.Replace("Draft", cell.Text, StringComparison.Ordinal);
        byte[] bytes = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(expected)];
        await Assert.That((await File.ReadAllBytesAsync(path)).AsSpan().SequenceEqual(bytes)).IsTrue();
        await file.PreviewAsync();
        window.UpdateLayout();
        FindCell(window)!.Text = "New edit";
        const string external = "Changed externally";
        await File.WriteAllTextAsync(path, external);
        await file.SaveAsync();
        await Assert.That(file.Dirty).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(external);
    }

    /// <summary>Finds the actual second cell on the second row.</summary>
    /// <param name="window">The running window.</param>
    /// <returns>The editor.</returns>
    private static TextBox? FindCell(MainWindow window)
    {
        foreach (var child in window.GetVisualDescendants())
        {
            if (child is TextBox box && AutomationProperties.GetName(box) == "Row 2, column 2")
            {
                return box;
            }
        }

        return null;
    }

    /// <summary>Decodes a real PNG only after an explicit preview request.</summary>
    /// <param name="window">The Master.</param>
    /// <param name="board">The project.</param>
    /// <param name="root">The local folder.</param>
    /// <returns>The image checks.</returns>
    private static async Task OpenImageAsync(MainWindow window, WorkspaceBoard board, string root)
    {
        const string file = "report.png";
        const int width = 128;
        const int height = 64;
        const int quality = 100;
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.MediumSeaGreen);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, quality);
        await File.WriteAllBytesAsync(Path.Combine(root, file), encoded.ToArray());
        await board.OpenFileAsync(file);
        var resource = board.Active.Selected!.Resource;
        await Assert.That(resource.ImageBytes.Length).IsEqualTo(0);
        await Assert.That(resource.ReadOnly).IsTrue();
        await resource.PreviewAsync();
        window.UpdateLayout();
        var rendered = false;
        foreach (var child in window.GetVisualDescendants())
        {
            rendered |= child is Image { IsEffectivelyVisible: true, Source.Size.Width: width };
        }

        await Assert.That(rendered).IsTrue();
        await resource.PreviewAsync();
        await Assert.That(resource.ImageBytes.Length).IsEqualTo(0);
    }

    /// <summary>Checks launch, expiration on tab closure, and exclusion from text replacement.</summary>
    /// <param name="board">The live workspace.</param>
    /// <param name="root">The project folder.</param>
    /// <returns>The launch checks.</returns>
    private static async Task OpenMediaAsync(WorkspaceBoard board, string root)
    {
        const string name = "sample.wav";
        var bytes = "RIFF0000WAVEtest"u8.ToArray();
        await File.WriteAllBytesAsync(Path.Combine(root, name), bytes);
        var search = await ProjectSearch.FindAsync(root, "WAVEtest", StringComparison.Ordinal, CancellationToken.None);
        await Assert.That(search.Hits.Length).IsEqualTo(0);
        await Assert.That(search.Skipped).IsEqualTo(0);
        await board.OpenFileAsync(name);
        var resource = board.Active.Selected!.Resource;
        await Assert.That(resource.UsesBrowser).IsTrue();
        Uri? opened = null;
        await resource.PlayAsync(address =>
        {
            opened = address;
            return Task.FromResult(true);
        });
        await Assert.That(opened).IsNotNull();
        var response = await _client.GetByteArrayAsync(opened);
        await Assert.That(response.AsSpan().SequenceEqual(bytes)).IsTrue();
        await board.ClosePageAsync();
        await Assert.That(async () => await _client.GetByteArrayAsync(opened)).Throws<HttpRequestException>();
    }

    /// <summary>Clicks the visible preview command in the selected workspace file.</summary>
    /// <param name="window">The running Master.</param>
    /// <param name="resource">The current document.</param>
    /// <param name="label">The command's accessible name.</param>
    /// <exception cref="InvalidOperationException">The expected action was unavailable.</exception>
    private static void ClickPreview(MainWindow window, WorkspaceResource resource, string label)
    {
        window.UpdateLayout();
        foreach (var child in window.GetVisualDescendants())
        {
            if (child is not Button { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } button
                || button.DataContext != resource || AutomationProperties.GetName(button) != label)
            {
                continue;
            }

            var point = button.TranslatePoint(button.Bounds.WithX(0).WithY(0).Center, window)!.Value;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            return;
        }

        throw new InvalidOperationException($"Missing document button {label}.");
    }

    /// <summary>Displays a Markdown document with a diagram in the active pane.</summary>
    /// <param name="window">The visible application.</param>
    /// <param name="board">The project.</param>
    /// <param name="root">The project root.</param>
    /// <returns>The preview checks.</returns>
    private static async Task ReviewDocumentsAsync(MainWindow window, WorkspaceBoard board, string root)
    {
        const string name = "workflow.md";
        const string text = "# Release process\n\nReview each change before shipping.\n\n```mermaid\nflowchart LR\nA[Draft] --> B[Review] --> C[Publish]\n```";
        await File.WriteAllTextAsync(Path.Combine(root, name), text);
        await board.OpenFileAsync(name);
        var resource = board.Active.Selected!.Resource;
        ClickPreview(window, resource, "Preview");
        await Wait.UntilAsync(() => resource.Previewing);
        window.UpdateLayout();
        await Pictures.SaveAsync(window, "document-review");
        var found = false;
        foreach (var child in window.GetVisualDescendants())
        {
            found |= child is MarkdownView { IsEffectivelyVisible: true };
        }

        await Assert.That(found).IsTrue();
        ClickPreview(window, resource, "Source");
        await Wait.UntilAsync(() => !resource.Previewing);
        window.UpdateLayout();
        var editor = window.FindDescendantOfType<CodeEditor>();
        await Assert.That(editor?.IsEffectivelyVisible).IsTrue();
        await Assert.That(editor?.DataContext).IsSameReferenceAs(resource);
        await Assert.That(resource.Text).IsEqualTo(text);
        await Assert.That(resource.Dirty).IsFalse();
    }
}
