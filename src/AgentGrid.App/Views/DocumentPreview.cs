// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace AgentGrid.App.Views;

/// <summary>Renders a bounded local snapshot without a web engine or document scripts.</summary>
internal sealed class DocumentPreview : ContentControl
{
    /// <summary>Space between document sections.</summary>
    private const int Gap = 8;

    /// <summary>The currently decoded image.</summary>
    private Bitmap? _bitmap;

    /// <summary>Initializes a new instance of the <see cref="DocumentPreview"/> class.</summary>
    public DocumentPreview()
    {
        HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
        DataContextChanged += (_, _) => Refresh();
    }

    /// <summary>Renders Markdown including fenced Mermaid blocks without loading external resources.</summary>
    /// <param name="text">The raw source.</param>
    /// <returns>Native blocks for the preview.</returns>
    /// <exception cref="IOException">The content exceeds preview limits.</exception>
    internal static Control Markdown(string text)
    {
        const int characterLimit = 64 * 1024;
        const int lineLimit = 1000;
        const int cellLimit = 4096;
        if (text.Length > characterLimit || text.AsSpan().Count('\n') >= lineLimit)
        {
            throw new IOException("Markdown preview supports up to 64 Ki characters and 1,000 lines.");
        }

        var panel = new StackPanel { Spacing = Gap };
        using var reader = new StringReader(text);
        var section = new System.Text.StringBuilder();
        var diagram = false;
        var columns = 0;
        var rows = 0;
        while (reader.ReadLine() is { } line)
        {
            var pipes = line.AsSpan().Count('|');
            columns = pipes == 0 ? 0 : Math.Max(columns, pipes + 1);
            rows = pipes == 0 ? 0 : rows + 1;
            if (columns * rows > cellLimit)
            {
                throw new IOException("Markdown table exceeds the 4,096 cell preview limit.");
            }

            if (line.Trim() != (diagram ? "```" : "```mermaid"))
            {
                _ = section.AppendLine(line);
                continue;
            }

            AddSection(panel, section.ToString(), diagram);
            _ = section.Clear();
            diagram = !diagram;
        }

        AddSection(panel, section.ToString(), diagram);
        return panel;
    }

    /// <summary>Checks pixel count before allocating the full image.</summary>
    /// <param name="bytes">The bounded snapshot.</param>
    /// <returns>The first frame.</returns>
    /// <exception cref="IOException">Invalid or oversized image.</exception>
    internal static Bitmap Decode(byte[] bytes)
    {
        const int maxPixels = 12_000_000;
        const int maxSide = 8192;
        using var data = new MemoryStream(bytes, false);
        using var codec = SKCodec.Create(data, out var result);
        if (result != SKCodecResult.Success)
        {
            throw new IOException("Invalid image.");
        }

        var info = codec.Info;
        if (info.Width is <= 0 or > maxSide || info.Height is <= 0 or > maxSide || info.Width * info.Height > maxPixels)
        {
            throw new IOException("Image exceeds 12 megapixels or 8,192 pixels per side.");
        }

        using var stream = new MemoryStream(bytes, false);
        return new(stream);
    }

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Refresh();
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Clear();
        base.OnDetachedFromVisualTree(e);
    }

    /// <inheritdoc/>
    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key != Key.S || e.KeyModifiers is not (KeyModifiers.Control or KeyModifiers.Meta) || DataContext is not WorkspaceResource { Table: true } resource)
        {
            return;
        }

        e.Handled = true;
        await resource.SaveAsync();
    }

    /// <summary>Adds a native text section or diagram.</summary>
    /// <param name="panel">The document.</param>
    /// <param name="source">The section.</param>
    /// <param name="diagram">Whether to render a diagram.</param>
    private static void AddSection(StackPanel panel, string source, bool diagram)
    {
        if (source.Length > 0)
        {
            panel.Children.Add(diagram ? MermaidDiagram.Render(source) : new MarkdownView { Text = source });
        }
    }

    /// <summary>Rebuilds the visible snapshot only while attached.</summary>
    private void Refresh()
    {
        Clear();
        if (VisualRoot is null || DataContext is not WorkspaceResource { Previewing: true } resource)
        {
            return;
        }

        try
        {
            Content = Render(resource);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Content = new TextBlock { Text = $"Preview unavailable. {error.Message}", TextWrapping = TextWrapping.Wrap };
        }
    }

    /// <summary>Creates only native controls for the selected format.</summary>
    /// <param name="resource">The current document.</param>
    /// <returns>The display control.</returns>
    private Control Render(WorkspaceResource resource)
    {
        if (resource.Notebook is { } notebook)
        {
            return new NotebookView { DataContext = notebook };
        }

        if (resource.Table)
        {
            return new TableEditor(resource);
        }

        if (resource.Binary)
        {
            _bitmap = Decode(resource.ImageBytes);
            return new Image { Source = _bitmap, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        }

        var body = resource.Extension switch
        {
            ".MMD" or ".MERMAID" => MermaidDiagram.Render(resource.Text),
            ".HTML" or ".HTM" => HtmlDocumentView.Render(resource.Text),
            _ => Markdown(resource.Text),
        };
        return new ScrollViewer { Content = body, Padding = new(Gap), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    /// <summary>Releases the previous native image.</summary>
    private void Clear()
    {
        Content = null;
        _bitmap?.Dispose();
        _bitmap = null;
    }
}
