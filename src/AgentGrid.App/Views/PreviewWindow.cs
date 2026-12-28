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
internal sealed partial class PreviewWindow : Window, IDisposable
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
    private readonly CheckBox _share = new() { Content = "I reviewed the annotation and included files for this draft" };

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
    internal PreviewWindow(Action<string, IReadOnlyDictionary<string, byte[][]>> add)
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
            Text = "Start your server first. A temporary profile isolates this page. The default annotation includes the origin, target, bounds and your note.",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        });
        panel.Children.Add(new TextBlock { Text = "Chromium executable" });
        panel.Children.Add(_executable);
        panel.Children.Add(new TextBlock { Text = "Local development URL" });
        panel.Children.Add(_address);
        panel.Children.Add(_connect);
        panel.Children.Add(Button("Open isolated preview", "Caption-web", async () =>
        {
            InvalidateReview();
            await _browser.OpenAsync(_executable.Text ?? string.Empty, _address.Text ?? string.Empty, _connect.IsChecked == true);
            _status.Text = "Preview opened. Choose a picker, then click an element or drag a region in the browser. Escape cancels.";
        }));
        var picks = new WrapPanel { ItemSpacing = SmallGap, LineSpacing = SmallGap };
        picks.Children.Add(Button("Select element", "Caption-cursor-default-click", () => PickAsync(false)));
        picks.Children.Add(Button("Select region", "Caption-selection", () => PickAsync(true)));
        picks.Children.Add(Button("Reload and retest", "Caption-reload", RetestAsync));
        panel.Children.Add(picks);
        ConfigureNote();
        panel.Children.Add(new TextBlock { Text = "Requested change" });
        panel.Children.Add(_note);
        panel.Children.Add(Button("Dictate note", "Caption-microphone", () => VoiceEditor.OpenAsync(_note, "Dictate preview note")));
        panel.Children.Add(Button("Review selection", "Caption-magnify", ReviewAsync));
        panel.Children.Add(Options());
        panel.Children.Add(new TextBlock { Text = "Annotation to add" });
        panel.Children.Add(_review);
        panel.Children.Add(_included);
        panel.Children.Add(_share);
        panel.Children.Add(Button("Add annotation to task draft", "Caption-note-plus", () => AddAsync(add)));
        panel.Children.Add(Button("Close preview", "Caption-close", () =>
        {
            Close();
            return Task.CompletedTask;
        }));
        _status.Margin = new(OuterMargin, SmallGap);
        DockPanel.SetDock(_status, Dock.Bottom);
        Content = new DockPanel { Children = { _status, new ScrollViewer { Content = panel } } };
        _executable.TextChanging += (_, _) => InvalidateReview();
        _address.TextChanging += (_, _) => InvalidateReview();
        _connect.IsCheckedChanged += (_, _) => InvalidateReview();
        Closed += (_, _) => Dispose();
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose()
    {
        if (_lifetime.IsCancellationRequested)
        {
            return;
        }

        _lifetime.Cancel();
        _lifetime.Dispose();
        _browser.Dispose();
    }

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
        _note.TextChanging += (_, _) => InvalidateReview();
    }

    /// <summary>Creates a guarded asynchronous action.</summary>
    /// <param name="text">The label.</param>
    /// <param name="symbol">The action template.</param>
    /// <param name="action">The action.</param>
    /// <returns>The button.</returns>
    private Button Button(string text, string symbol, Func<Task> action)
    {
        var button = ButtonPresentation.Create(text, symbol);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Click += (_, _) => _ = RunAsync(button, action);
        return button;
    }

    /// <summary>Reports recoverable failures without an asynchronous event handler.</summary>
    /// <param name="button">The initiating button.</param>
    /// <param name="action">The action.</param>
    /// <returns>The guarded task.</returns>
    private async Task RunAsync(Button button, Func<Task> action)
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0)
        {
            return;
        }

        button.IsEnabled = false;
        try
        {
            await action();
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException
            or System.Text.Json.JsonException or UnauthorizedAccessException or System.Net.Http.HttpRequestException or System.Net.WebSockets.WebSocketException
            or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            InvalidateReview();
            _status.Text = error.Message;
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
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
        _extras.Clear();
        _included.IsVisible = false;
        _included.Text = string.Empty;
        _selection = null;
        _review.Text = string.Empty;
        _share.IsChecked = false;
    }
}
