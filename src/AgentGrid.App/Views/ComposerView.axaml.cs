// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace AgentGrid.App.Views;

/// <summary>Shows the prompt and takes text, images and files from the clipboard, from other windows and from disk.</summary>
internal sealed partial class ComposerView : UserControl
{
    /// <summary>Checks the prompt for spelling.</summary>
    private readonly SpellingBox _spelling;

    /// <summary>The single owned desktop review window.</summary>
    private DesktopWindow? _desktop;

    /// <summary>Initializes a new instance of the <see cref="ComposerView"/> class.</summary>
    public ComposerView()
    {
        InitializeComponent();
        InitializeDraft();
        InitializeMentions();
        AddHandler(KeyDownEvent, OnOptionsKey, RoutingStrategies.Tunnel);
        DesktopButton.IsVisible = OperatingSystem.IsWindows() || AgentGrid.App.Desktop.ComputerUseService.IsInstalled;
        if (AgentGrid.App.Desktop.ComputerUseService.IsInstalled)
        {
            var label = OperatingSystem.IsWindows() ? "Computer / Browser" : "Browser Use";
            DesktopButton.Content = label;
            Avalonia.Automation.AutomationProperties.SetName(DesktopButton, label);
            ToolTip.SetTip(DesktopButton, $"{label} · Review a capture before sharing or approving one button");
        }

        DesktopButton.Click += OnDesktopClick;
        InitializeDictation();
        PromptBox.AddHandler(KeyDownEvent, OnReferenceKey, RoutingStrategies.Tunnel);
        PromptBox.AddHandler(KeyDownEvent, OnPromptKeyDown, RoutingStrategies.Tunnel);
        PromptBox.PastingFromClipboard += OnPasting;
        AttachButton.Click += OnAttachClick;
        _spelling = new(PromptBox);
        DataContextChanged += (_, _) => _spelling.Spelling = (DataContext as MainViewModel)?.Spelling;
        DragDrop.SetAllowDrop(Box, value: true);
        DragDrop.AddDragOverHandler(Box, OnDragOver);
        DragDrop.AddDropHandler(Box, OnDrop);
    }

    /// <summary>Gets what checks the prompt for spelling.</summary>
    internal SpellingBox SpellCheck => _spelling;

    /// <summary>Gets what the user is about to send.</summary>
    private ComposerViewModel? Composer => (DataContext as MainViewModel)?.Composer;

    /// <summary>Opens project-scoped management independently of task tool selection.</summary>
    /// <param name="sender">The management button.</param>
    /// <param name="args">The activation event.</param>
    internal void OnManageProjectTools(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel main || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var window = new SharedToolsWindow(new(main));
        window.Show(owner);
    }

    /// <summary>Inserts a public alias into the current project draft without requesting a value.</summary>
    /// <param name="sender">The request button.</param>
    /// <param name="args">The activation event.</param>
    internal async void OnRequestSecret(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel main || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var project = main.Projects.Selected.Info;
        var marker = await new SecretRequestWindow(project).ShowDialog<string?>(owner);
        if (marker is null || main.Projects.Selected.Info.Id != project.Id)
        {
            return;
        }

        main.Composer.Prompt = $"{main.Composer.Prompt.TrimEnd()} {marker}".TrimStart();
        _ = PromptBox.Focus();
        PromptBox.CaretIndex = main.Composer.Prompt.Length;
    }

    /// <summary>Inserts a command without submitting the draft.</summary>
    /// <param name="sender">Chosen provider command.</param>
    /// <param name="args">Activation event.</param>
    internal void OnCommandChoice(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: AgentGrid.Core.Contracts.SkillInfo command } || DataContext is not MainViewModel main)
        {
            return;
        }

        main.ProviderCommands.Choose(command);
        _ = PromptBox.Focus();
        PromptBox.CaretIndex = PromptBox.Text?.Length ?? 0;
    }

    /// <summary>Takes what is on the clipboard.</summary>
    /// <returns>A task that ends when it is in the prompt.</returns>
    internal async Task PasteAsync()
    {
        if (Composer is not { } composer || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        if (await clipboard.TryGetFilesAsync() is { Length: > 0 } files)
        {
            AddFiles(composer, files);
            return;
        }

        // Office programs offer text also as a picture, so the text comes first.
        if (await clipboard.TryGetTextAsync() is { Length: > 0 } text)
        {
            InsertText(composer, text);
            return;
        }

        using var picture = await clipboard.TryGetBitmapAsync();
        if (picture is not null)
        {
            composer.AddPicture(picture);
        }
    }

    /// <summary>Removes one selection without changing the prompt.</summary>
    /// <param name="sender">The remove button.</param>
    /// <param name="args">The click.</param>
    internal void OnRemoveReference(object? sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: ProjectReference reference })
        {
            _ = Composer?.References.Remove(reference);
        }
    }

    /// <summary>Shows that files can be dropped here.</summary>
    /// <param name="sender">The box.</param>
    /// <param name="args">What the user drags.</param>
    private static void OnDragOver(object? sender, DragEventArgs args)
    {
        var fits = args.DataTransfer.Contains(DataFormat.File) || args.DataTransfer.Contains(DataFormat.Text) || args.DataTransfer.Contains(DataFormat.Bitmap);
        args.DragEffects = fits ? DragDropEffects.Copy : DragDropEffects.None;
        args.Handled = true;
    }

    /// <summary>Shows the reference selector for the current project.</summary>
    /// <param name="sender">The reference button.</param>
    /// <param name="args">The click.</param>
    private async void OnReferenceClick(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel { IsSending: false } main || TopLevel.GetTopLevel(this) is not Window owner || main.GetReferenceSource() is not { } source)
        {
            return;
        }

        var scope = _draftScope;
        var picker = new ReferencePicker(source.Place, source.Link);
        if (await picker.ShowDialog<ProjectReference?>(owner) is { } reference && scope == _draftScope)
        {
            main.Composer.References.Add(reference);
        }

        _ = PromptBox.Focus();
    }

    /// <summary>Opens the project reference picker from the prompt.</summary>
    /// <param name="sender">The text box.</param>
    /// <param name="args">The key.</param>
    private void OnReferenceKey(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.F || args.KeyModifiers is not ((KeyModifiers.Control | KeyModifiers.Shift) or (KeyModifiers.Meta | KeyModifiers.Shift)))
        {
            return;
        }

        args.Handled = true;
        OnReferenceClick(sender, args);
    }

    /// <summary>Sends with Enter, leaves Shift+Enter for a new line, and preserves explicit command shortcuts.</summary>
    /// <param name="sender">The text box.</param>
    /// <param name="args">The key.</param>
    private void OnPromptKeyDown(object? sender, KeyEventArgs args)
    {
        if (HandleMentionKey(args) || args.Key != Key.Enter || (args.KeyModifiers & KeyModifiers.Alt) != 0)
        {
            return;
        }

        var command = (args.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        var shift = (args.KeyModifiers & KeyModifiers.Shift) != 0;
        if (shift && !command)
        {
            return;
        }

        args.Handled = true;
        if (DataContext is not MainViewModel main)
        {
            return;
        }

        if (!command)
        {
            _ = main.SubmitAsync();
            return;
        }

        _ = shift ? main.QueueAsync() : main.SendAsync();
    }

    /// <summary>Replaces the text box's own paste, which knows only text.</summary>
    /// <param name="sender">The text box.</param>
    /// <param name="args">The event.</param>
    private void OnPasting(object? sender, RoutedEventArgs args)
    {
        args.Handled = true;
        _ = PasteAsync();
    }

    /// <summary>Takes what the user drops.</summary>
    /// <param name="sender">The box.</param>
    /// <param name="args">What was dropped.</param>
    private void OnDrop(object? sender, DragEventArgs args)
    {
        if (Composer is not { } composer)
        {
            return;
        }

        args.Handled = true;
        if (args.DataTransfer.TryGetFiles() is { Length: > 0 } files)
        {
            AddFiles(composer, files);
        }
        else if (args.DataTransfer.TryGetText() is { Length: > 0 } text)
        {
            InsertText(composer, text);
        }
        else if (args.DataTransfer.TryGetBitmap() is { } picture)
        {
            using (picture)
            {
                composer.AddPicture(picture);
            }
        }
    }

    /// <summary>Lets the user choose files.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The event.</param>
    private void OnAttachClick(object? sender, RoutedEventArgs args) => _ = ChooseAsync();

    /// <summary>Opens or activates desktop review without submitting the draft.</summary>
    /// <param name="sender">The desktop button.</param>
    /// <param name="args">The activation event.</param>
    private void OnDesktopClick(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel main || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        if (_desktop is { } existing)
        {
            existing.Activate();
            return;
        }

        static AgentGrid.App.Desktop.IDesktopService CreateService(int port) =>
            port == 0 && !AgentGrid.App.Desktop.ComputerUseService.IsInstalled
                ? new AgentGrid.App.Desktop.WindowsDesktopService()
                : new AgentGrid.App.Desktop.ComputerUseService(port);
        var model = new DesktopViewModel(CreateService(0), main.OnlineNodes(), main.Composer.AddPreview, CreateService) { BrowserMode = !OperatingSystem.IsWindows() };
        _desktop = new(model);
        _desktop.Closed += (_, _) => _desktop = null;
        _desktop.Show(owner);
    }

    /// <summary>Lets the user choose files.</summary>
    /// <returns>A task that ends when they are in the prompt.</returns>
    private async Task ChooseAsync()
    {
        if (Composer is not { } composer || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        var scope = _draftScope;
        var files = await storage.OpenFilePickerAsync(new() { Title = "Attach files", AllowMultiple = true });
        if (scope != _draftScope || composer != Composer)
        {
            return;
        }

        AddFiles(composer, files);
        _ = PromptBox.Focus();
    }

    /// <summary>Adds files. A folder is only named, because agents can look into it themselves.</summary>
    /// <param name="composer">The prompt.</param>
    /// <param name="items">The files and folders.</param>
    private void AddFiles(ComposerViewModel composer, IReadOnlyList<IStorageItem> items)
    {
        foreach (var item in items)
        {
            if (item.TryGetLocalPath() is not { } path)
            {
                continue;
            }

            if (File.Exists(path))
            {
                composer.AddFile(path);
            }
            else
            {
                PromptBox.SelectedText = path;
            }
        }
    }

    /// <summary>Reviews a pasted prompt link before it changes the draft.</summary>
    /// <param name="composer">The composer.</param>
    /// <param name="text">The pasted text.</param>
    /// <returns>Whether this was a prompt link.</returns>
    private bool PreviewPromptLink(ComposerViewModel composer, string text)
    {
        if (!text.StartsWith("agentgrid://", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        composer.PromptLink = text;
        composer.PreviewLink();
        ComposerOptions.IsChecked = true;
        UpdateLayout();
        DraftsButton.Flyout?.ShowAt(DraftsButton);
        return true;
    }

    /// <summary>Toggles secondary composer controls without changing the draft.</summary>
    /// <param name="sender">The composer.</param>
    /// <param name="args">The key.</param>
    private void OnOptionsKey(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.O || args.KeyModifiers is not ((KeyModifiers.Control | KeyModifiers.Shift) or (KeyModifiers.Meta | KeyModifiers.Shift)))
        {
            return;
        }

        args.Handled = true;
        ComposerOptions.IsChecked = !ComposerOptions.IsChecked;
        if (ComposerOptions.IsChecked == true)
        {
            UpdateLayout();
            _ = DraftsButton.Focus();
        }
        else
        {
            _ = PromptBox.Focus();
        }
    }
}
