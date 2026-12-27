// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace AgentGrid.App.Views;

/// <summary>Reviews local preview metadata before adding it to a task draft.</summary>
internal sealed class PreviewWindow : Window, IDisposable
{
    /// <summary>The initial width.</summary>
    private const int WindowWidth = 660;

    /// <summary>The initial height.</summary>
    private const int WindowHeight = 920;

    /// <summary>The narrowest window.</summary>
    private const int MinimumWidth = 480;

    /// <summary>The shortest window.</summary>
    private const int MinimumHeight = 400;

    /// <summary>The regular spacing.</summary>
    private const int Gap = 10;

    /// <summary>The space between picker buttons.</summary>
    private const int SmallGap = 8;

    /// <summary>The outer margin.</summary>
    private const int OuterMargin = 20;

    /// <summary>The heading size.</summary>
    private const int HeadingSize = 22;

    /// <summary>The height of the change editor.</summary>
    private const int NoteHeight = 70;

    /// <summary>The minimum height of the review.</summary>
    private const int ReviewHeight = 150;

    /// <summary>The isolated browser.</summary>
    private readonly PreviewBrowser _browser = new();

    /// <summary>The explicitly chosen executable.</summary>
    private readonly TextBox _executable = Field("Chromium executable", "Full path of Chrome, Edge or Chromium");

    /// <summary>The explicitly chosen page.</summary>
    private readonly TextBox _address = Field("Local development URL", "http://localhost:5173/");

    /// <summary>The connection consent.</summary>
    private readonly CheckBox _connect = new() { Content = "Allow this local page to open and read selection bounds" };

    /// <summary>The sharing consent.</summary>
    private readonly CheckBox _share = new() { Content = "I reviewed the annotation and allow adding it to the task draft" };

    /// <summary>The requested change.</summary>
    private readonly TextBox _note = Field("Requested preview change", "Describe the change");

    /// <summary>The exact draft content.</summary>
    private readonly TextBox _review = new() { IsReadOnly = true, AcceptsReturn = true, MinHeight = ReviewHeight, TextWrapping = Avalonia.Media.TextWrapping.Wrap };

    /// <summary>The status and recovery hint.</summary>
    private readonly TextBlock _status = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };

    /// <summary>The reviewed selection.</summary>
    private PreviewSelection? _selection;

    /// <summary>Initializes a new instance of the <see cref="PreviewWindow"/> class.</summary>
    /// <param name="add">Adds a reviewed annotation to the composer.</param>
    internal PreviewWindow(Action<string> add)
    {
        Title = "Project preview";
        Width = WindowWidth;
        Height = WindowHeight;
        MinWidth = MinimumWidth;
        MinHeight = MinimumHeight;
        AutomationProperties.SetName(_review, "Annotation preview sent to task draft");
        var panel = new StackPanel { Spacing = Gap, Margin = new(OuterMargin) };
        panel.Children.Add(new TextBlock { Text = "Project preview", FontSize = HeadingSize });
        panel.Children.Add(new TextBlock
        {
            Text = "Start your development server first. The browser uses a fresh temporary profile. Page text, images and form values are never captured. URL paths are kept local.",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        });
        panel.Children.Add(new TextBlock { Text = "Chromium executable" });
        panel.Children.Add(_executable);
        panel.Children.Add(new TextBlock { Text = "Local development URL" });
        panel.Children.Add(_address);
        panel.Children.Add(_connect);
        panel.Children.Add(Button("Open isolated preview", async () =>
        {
            await _browser.OpenAsync(_executable.Text ?? string.Empty, _address.Text ?? string.Empty, _connect.IsChecked == true);
            _status.Text = "Preview opened. Choose a picker, then click an element or drag a region in the browser. Escape cancels.";
        }));
        var picks = new StackPanel { Orientation = Orientation.Horizontal, Spacing = SmallGap };
        picks.Children.Add(Button("Select element", () => PickAsync(false)));
        picks.Children.Add(Button("Select region", () => PickAsync(true)));
        panel.Children.Add(picks);
        ConfigureNote();
        panel.Children.Add(new TextBlock { Text = "Requested change" });
        panel.Children.Add(_note);
        panel.Children.Add(Button("Review selection", async () =>
        {
            _selection = await _browser.ReadAsync();
            _review.Text = _selection.Review(_note.Text ?? string.Empty, true);
            _share.IsChecked = false;
            _status.Text = "Review the exact text below. Adding it keeps the task unsent so you can review its destination and send it yourself.";
        }));
        panel.Children.Add(new TextBlock { Text = "Annotation to add" });
        panel.Children.Add(_review);
        panel.Children.Add(_share);
        panel.Children.Add(Button("Add annotation to task draft", async () =>
        {
            var selection = _selection ?? throw new InvalidOperationException("Review a selection first.");
            var text = selection.Review(_note.Text ?? string.Empty, _share.IsChecked == true);
            await _browser.ValidateAsync(selection);
            add(text);
            Close();
        }));
        panel.Children.Add(Button("Close preview", () =>
        {
            Close();
            return Task.CompletedTask;
        }));
        panel.Children.Add(_status);
        Content = new ScrollViewer { Content = panel };
        Closed += (_, _) => Dispose();
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => _browser.Dispose();

    /// <summary>Creates a named input.</summary>
    /// <param name="name">The accessible name.</param>
    /// <param name="hint">The placeholder.</param>
    /// <returns>The input.</returns>
    private static TextBox Field(string name, string hint)
    {
        var box = new TextBox { PlaceholderText = hint };
        AutomationProperties.SetName(box, name);
        return box;
    }

    /// <summary>Configures the user-authored change and clears stale approval when it changes.</summary>
    private void ConfigureNote()
    {
        _note.AcceptsReturn = true;
        _note.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        _note.MinHeight = NoteHeight;
        _note.MaxLength = PreviewSelection.MaximumNoteLength;
        _note.TextChanged += (_, _) => InvalidateReview();
    }

    /// <summary>Creates a guarded asynchronous action.</summary>
    /// <param name="text">The label.</param>
    /// <param name="action">The action.</param>
    /// <returns>The button.</returns>
    private Button Button(string text, Func<Task> action)
    {
        var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += (_, _) => _ = RunAsync(button, action);
        return button;
    }

    /// <summary>Reports recoverable failures without an asynchronous event handler.</summary>
    /// <param name="button">The initiating button.</param>
    /// <param name="action">The action.</param>
    /// <returns>The guarded task.</returns>
    private async Task RunAsync(Button button, Func<Task> action)
    {
        button.IsEnabled = false;
        try
        {
            await action();
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException
            or System.Net.Http.HttpRequestException or System.Net.WebSockets.WebSocketException
            or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            InvalidateReview();
            _status.Text = $"{error.Message} Close this preview and reopen it to retry.";
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    /// <summary>Starts a new selection and clears stale consent.</summary>
    /// <param name="region">Whether to use a region.</param>
    /// <returns>The picking task.</returns>
    private async Task PickAsync(bool region)
    {
        InvalidateReview();
        await _browser.PickAsync(region);
        _status.Text = "Choose in the preview browser, then return here and review the selection. Escape cancels the picker.";
    }

    /// <summary>Clears a review when the note or selection changes.</summary>
    private void InvalidateReview()
    {
        _selection = null;
        _review.Text = string.Empty;
        _share.IsChecked = false;
    }
}
