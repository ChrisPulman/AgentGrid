// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AgentGrid.App.Views;

/// <summary>Compares bounded snapshots using inert native controls only.</summary>
internal sealed class ReviewPairView : ContentControl
{
    /// <summary>The maximum compressed image snapshot size.</summary>
    private const int MaximumImageBytes = 16 * 1024 * 1024;

    /// <summary>The maximum UTF-8 HTML snapshot size.</summary>
    private const int MaximumHtmlBytes = 1024 * 1024;

    /// <summary>The spacing inside and between comparison cards.</summary>
    private const int Gap = 12;

    /// <summary>The smallest readable side width before horizontal scrolling.</summary>
    private const int MinimumSideWidth = 240;

    /// <summary>The strict snapshot decoder.</summary>
    private static readonly UTF8Encoding _utf8 = new(false, true);

    /// <summary>Images owned by the currently visible pair.</summary>
    private readonly List<Bitmap> _bitmaps = [];

    /// <summary>Initializes a new instance of the <see cref="ReviewPairView"/> class.</summary>
    public ReviewPairView()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
    }

    /// <summary>Gets the availability of visual comparison for the selected file.</summary>
    public static FuncValueConverter<string, bool> CanPreview { get; } = new(static path => path is not null && Supports(path));

    /// <summary>Checks whether a file has a supported inert visual preview.</summary>
    /// <param name="path">The display path, never opened by this control.</param>
    /// <returns>Whether an image or HTML snapshot can be shown.</returns>
    internal static bool Supports(string path) => Path.GetExtension(path).ToUpperInvariant() is
        ".PNG" or ".JPG" or ".JPEG" or ".GIF" or ".BMP" or ".WEBP" or ".ICO" or ".HTML" or ".HTM";

    /// <summary>Replaces both sides with local byte snapshots; no paths or URLs are opened.</summary>
    /// <param name="path">The selected file's format.</param>
    /// <param name="before">Original bytes, or null for an added file.</param>
    /// <param name="after">Candidate bytes, or null for a deleted file.</param>
    internal void ShowPair(string path, byte[]? before, byte[]? after)
    {
        Clear();
        AutomationProperties.SetName(this, "Visual comparison");
        var pair = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = Gap };
        pair.Children.Add(Side(path, before, "Before", "File did not exist before this change."));
        var candidate = Side(path, after, "After", "File is absent after this change.");
        Grid.SetColumn(candidate, 1);
        pair.Children.Add(candidate);
        Content = new ScrollViewer { Content = pair, Padding = new(Gap), HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    /// <summary>Releases all owned decoded images and removes snapshot content.</summary>
    internal void Clear()
    {
        Content = null;
        foreach (var bitmap in _bitmaps)
        {
            bitmap.Dispose();
        }

        _bitmaps.Clear();
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Clear();
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Creates a wrapping status message.</summary>
    /// <param name="text">The status.</param>
    /// <returns>The native message.</returns>
    private static TextBlock Message(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    /// <summary>Builds one labelled card with independently scrollable content.</summary>
    /// <param name="path">The snapshot format.</param>
    /// <param name="bytes">The side's bounded bytes.</param>
    /// <param name="label">The accessible side label.</param>
    /// <param name="absent">The explicit absence message.</param>
    /// <returns>The comparison card.</returns>
    private Border Side(string path, byte[]? bytes, string label, string absent)
    {
        var panel = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = Gap };
        panel.Children.Add(new TextBlock { Text = label, FontWeight = FontWeight.SemiBold });
        var preview = new ScrollViewer
        {
            Content = bytes is null ? Message(absent) : Snapshot(path, bytes, label),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = true,
        };
        AutomationProperties.SetName(preview, $"{label} snapshot");
        Grid.SetRow(preview, 1);
        panel.Children.Add(preview);
        var card = new Border { Child = panel, Padding = new(Gap), MinWidth = MinimumSideWidth, BorderThickness = new(1), CornerRadius = new(Gap) };
        _ = card.Bind(Border.BorderBrushProperty, this.GetResourceObservable("ThemeBorderLowBrush"));
        AutomationProperties.SetName(card, label);
        return card;
    }

    /// <summary>Renders a format-checked snapshot and reports invalid input locally.</summary>
    /// <param name="path">The snapshot format.</param>
    /// <param name="bytes">The supplied snapshot.</param>
    /// <param name="label">The side's accessible name.</param>
    /// <returns>Native inert content or an explicit unavailable message.</returns>
    private Control Snapshot(string path, byte[] bytes, string label)
    {
        if (!Supports(path))
        {
            return Message("Visual comparison is unavailable for this file type.");
        }

        var html = Path.GetExtension(path).ToUpperInvariant() is ".HTML" or ".HTM";
        if (bytes.Length > (html ? MaximumHtmlBytes : MaximumImageBytes))
        {
            return Message("Snapshot exceeds the visual comparison size limit.");
        }

        try
        {
            if (html)
            {
                var text = _utf8.GetString(bytes).TrimStart('\uFEFF');
                return HtmlDocumentView.Render(text);
            }

            var bitmap = DocumentPreview.Decode(bytes);
            _bitmaps.Add(bitmap);
            var image = new Image { Source = bitmap, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
            AutomationProperties.SetName(image, $"{label} image");
            return image;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return Message("Snapshot cannot be displayed: invalid or unsupported content.");
        }
    }
}
