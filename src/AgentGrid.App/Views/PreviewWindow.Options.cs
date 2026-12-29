// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.App.Services;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AgentGrid.App.Views;

/// <summary>Offers individually reviewed additions to the base annotation.</summary>
internal sealed partial class PreviewWindow
{
    /// <summary>JPEG-free screenshot group.</summary>
    private const string Screenshot = "screenshot";

    /// <summary>Ordered sequence of reviewed PNG files.</summary>
    private const string Recording = "recording";

    /// <summary>Only includes positively approved groups.</summary>
    private readonly Dictionary<string, byte[][]> _extras = [with(StringComparer.Ordinal)];

    /// <summary>Visible list of approved additions.</summary>
    private readonly TextBlock _included = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap };

    /// <summary>Stops recording when the window closes.</summary>
    private readonly CancellationTokenSource _lifetime = new();

    /// <summary>Serializes actions across buttons.</summary>
    private int _busy;

    /// <summary>Displays all captured data, with no default inclusion.</summary>
    /// <param name="kind">The item label.</param>
    /// <param name="data">The exact bytes.</param>
    /// <param name="images">Whether to display PNG files.</param>
    /// <returns>Explicit inclusion only.</returns>
    internal async Task<bool> InspectAsync(string kind, byte[][] data, bool images)
    {
        var dialog = new Window
        {
            Title = $"Review {kind}",
            Width = WindowWidth,
            MaxHeight = WindowWidth,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var content = new StackPanel { Margin = new(OuterMargin), Spacing = Gap };
        var pictures = new List<Bitmap>();
        try
        {
            foreach (var bytes in data)
            {
                if (images)
                {
                    await using var stream = new MemoryStream(bytes);
                    var bitmap = new Bitmap(stream);
                    pictures.Add(bitmap);
                    content.Children.Add(new TextBlock { Text = $"Frame {pictures.Count} of {data.Length}" });
                    content.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Uniform });
                }
                else
                {
                    content.Children.Add(new SelectableTextBlock { Text = Encoding.UTF8.GetString(bytes), TextWrapping = TextWrapping.Wrap });
                }
            }

            var include = ButtonPresentation.Create($"Include {kind}", "Caption-plus");
            include.Classes.Add("primary");
            var exclude = ButtonPresentation.Create("Exclude", "Caption-minus");
            include.Click += (_, _) => dialog.Close(true);
            exclude.Click += (_, _) => dialog.Close(false);
            exclude.IsCancel = true;
            var actions = new WrapPanel { Margin = new(OuterMargin), ItemSpacing = SmallGap, Children = { exclude, include } };
            DockPanel.SetDock(actions, Dock.Bottom);
            dialog.Content = new DockPanel { Children = { actions, new ScrollViewer { Content = content } } };
            return await dialog.ShowDialog<bool>(this);
        }
        finally
        {
            foreach (var picture in pictures)
            {
                picture.Dispose();
            }
        }
    }

    /// <summary>Builds the opt-in capture controls.</summary>
    /// <returns>The controls in a collapsed section.</returns>
    private Expander Options()
    {
        var buttons = new WrapPanel { ItemSpacing = SmallGap, LineSpacing = SmallGap };
        buttons.Children.Add(Button("Selector", "Caption-code-tags", () => CaptureAsync("selector")));
        buttons.Children.Add(Button("Source location", "Caption-file-code", () => CaptureAsync("source")));
        buttons.Children.Add(Button("Sanitised HTML", "Caption-language-html5", () => CaptureAsync("html")));
        buttons.Children.Add(Button("Computed styles", "Caption-palette", () => CaptureAsync("styles")));
        buttons.Children.Add(Button("Screenshot", "Caption-camera", () => CaptureAsync(Screenshot)));
        buttons.Children.Add(Button("Record 3 seconds", "Caption-video", () => CaptureAsync(Recording)));
        buttons.Children.Add(Button("Remove all", "Caption-delete-sweep", () =>
        {
            _extras.Clear();
            _included.IsVisible = false;
            _included.Text = string.Empty;
            _share.IsChecked = false;
            return Task.CompletedTask;
        }));
        var panel = new StackPanel { Spacing = Gap };
        panel.Children.Add(new TextBlock
        {
            Text = "Review the selection first. Each button captures one item for review. Images can include visible text and other private information. Inspect every frame before including it.",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(buttons);
        return new() { Header = "Optional design context", Content = panel };
    }

    /// <summary>Reads a new selection and discards earlier approvals.</summary>
    /// <returns>The review operation.</returns>
    private async Task ReviewAsync()
    {
        InvalidateReview();
        var selection = await _browser.ReadAsync();
        _review.Text = selection.Review(_note.Text ?? string.Empty, true);
        _selection = selection;
        _status.Text = "Review the annotation and optional files. Adding them leaves the task unsent.";
    }

    /// <summary>Reloads the original page and obtains fresh bounds.</summary>
    /// <returns>The new review.</returns>
    private async Task RetestAsync()
    {
        InvalidateReview();
        var original = await _browser.ReadAsync();
        _ = await PreviewRetest.ReloadAsync(_browser, original);
        await ReviewAsync();
        _status.Text = "Reloaded and located the target. Review the new bounds and capture any attachments again.";
    }

    /// <summary>Captures and reviews a single category without changing the draft.</summary>
    /// <param name="kind">The requested attachment type.</param>
    /// <returns>The approval flow.</returns>
    private async Task CaptureAsync(string kind)
    {
        var selection = RequireSelection();
        _share.IsChecked = false;
        _status.Text = $"Capturing {kind}…";
        var images = kind is Screenshot or Recording;
        var data = images
            ? await PreviewPixels.CaptureAsync(_browser, selection, kind == Recording, _lifetime.Token)
            : [Encoding.UTF8.GetBytes(await PreviewContext.ReadAsync(_browser, selection, kind))];
        await CheckAsync(selection);
        var include = await InspectAsync(kind, data, images);
        await CheckAsync(selection);
        if (include)
        {
            _extras[kind] = data;
        }
        else
        {
            _ = _extras.Remove(kind);
        }

        _share.IsChecked = false;
        _included.Text = _extras.Count == 0 ? string.Empty : $"Included • {string.Join(", ", _extras.Keys)}";
        _included.IsVisible = _extras.Count > 0;
        _status.Text = include ? "Included for this selection only." : "Excluded from the draft.";
    }

    /// <summary>Retrieves a selection with current local consent to inspect it.</summary>
    /// <returns>The reviewed selection.</returns>
    /// <exception cref="InvalidOperationException">No current review.</exception>
    private PreviewSelection RequireSelection() => _selection ?? throw new InvalidOperationException("Review a selection first.");

    /// <summary>Checks for navigation and concurrent edits.</summary>
    /// <param name="selection">The reviewed target.</param>
    /// <returns>The validation.</returns>
    /// <exception cref="InvalidOperationException">The review changed.</exception>
    private async Task CheckAsync(PreviewSelection selection)
    {
        await _browser.ValidateAsync(selection);
        if (_selection != selection || _connect.IsChecked != true || _lifetime.IsCancellationRequested)
        {
            throw new InvalidOperationException("Review the current selection again.");
        }
    }

    /// <summary>Transfers only the final approved payload.</summary>
    /// <param name="add">The composer callback.</param>
    /// <returns>The final check.</returns>
    private async Task AddAsync(Action<string, IReadOnlyDictionary<string, byte[][]>> add)
    {
        var selection = RequireSelection();
        await CheckAsync(selection);
        var text = selection.Review(_note.Text ?? string.Empty, _share.IsChecked == true);
        add(text, _extras);
        Close();
    }
}
