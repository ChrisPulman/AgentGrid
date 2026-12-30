// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using AgentGrid.App.Plugins;
using AgentGrid.App.Services;
using Avalonia.Threading;

namespace AgentGrid.App.ViewModels;

/// <summary>Owns the content and lifetime of one workspace tab.</summary>
internal sealed partial class WorkspaceResource : ViewModel, IAsyncDisposable
{
    /// <summary>The bounded terminal read interval.</summary>
    private const int ReadIntervalMilliseconds = 750;

    /// <summary>The resource operation cancellation.</summary>
    private readonly CancellationTokenSource _lifetime = new();

    /// <summary>The local root available for editable files.</summary>
    private readonly string? _localRoot;

    /// <summary>The local host whose effective limits authorize editing.</summary>
    private readonly HostViewModel? _local;

    /// <summary>The draft destination for explicitly selected terminal output.</summary>
    private readonly Action<string> _draft;

    /// <summary>Reads the currently authorized declarative editor contributions.</summary>
    private readonly Func<PluginManifest[]> _plugins;

    /// <summary>The terminal read timer.</summary>
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(ReadIntervalMilliseconds) };

    /// <summary>The original file snapshot used to detect conflicting saves.</summary>
    private WorkspaceDocument? _original;

    /// <summary>Whether loading or saving is in progress.</summary>
    private int _busy;

    /// <summary>Whether the tab has been closed.</summary>
    private int _closed;

    /// <summary>The last known filesystem write permission.</summary>
    private bool _writable;

    /// <summary>Initializes a new instance of the <see cref="WorkspaceResource"/> class.</summary>
    /// <param name="tab">The stable tab description.</param>
    /// <param name="project">The owning project.</param>
    /// <param name="localRoot">The local root, when the project is available on this computer.</param>
    /// <param name="local">The active local host.</param>
    /// <param name="draft">Adds reviewed output to the prompt draft.</param>
    /// <param name="plugins">Reads active editor contributions, or uses the application runtime.</param>
    internal WorkspaceResource(WorkspaceTab tab, ProjectViewModel project, string? localRoot, HostViewModel? local, Action<string> draft, Func<PluginManifest[]>? plugins = null)
    {
        Tab = tab;
        Project = project;
        _localRoot = localRoot;
        _draft = draft;
        _local = local;
        _plugins = plugins ?? (static () => PluginRuntime.Active);
        if (IsFile)
        {
            PluginRuntime.Changed += OnPluginsChanged;
        }

        if (local is not null && IsFile)
        {
            local.PropertyChanged += OnPermissionChanged;
        }

        _timer.Tick += OnRead;
    }

    /// <summary>Gets the stable tab description.</summary>
    public WorkspaceTab Tab { get; private set => Set(ref field, value); }

    /// <summary>Gets the current project changes for explicit inspection.</summary>
    public ProjectViewModel Project { get; }

    /// <summary>Gets a value indicating whether the tab contains an editable file.</summary>
    public bool IsFile => Tab.Kind == "file";

    /// <summary>Gets a value indicating whether the tab contains a terminal.</summary>
    public bool IsTerminal => Tab.Kind == "terminal";

    /// <summary>Gets a value indicating whether the tab shows current project changes.</summary>
    public bool IsDiff => Tab.Kind == "diff";

    /// <summary>Gets a value indicating whether the tab describes a web address.</summary>
    public bool IsUrl => Tab.Kind == "url";

    /// <summary>Gets a value indicating whether the edited file differs from its original snapshot.</summary>
    public bool Dirty => IsFile && _original is { } original && (Text != original.Text || EncodingName != original.Encoding || LineEnding != Preserve);

    /// <summary>Gets a value indicating whether editing is currently restricted.</summary>
    public bool ReadOnly => !_writable || _local is not { IsOnline: true, AllowsLocalEdits: true };

    /// <summary>Gets a value indicating whether the file was loaded successfully.</summary>
    public bool Ready
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(CanInsertPluginSnippet));
            }
        }
    }

    /// <summary>Gets a value indicating whether the reviewed URL can be opened.</summary>
    public bool CanOpen => Address is not null;

    /// <summary>Gets the validated HTTP or HTTPS address.</summary>
    public Uri? Address => Uri.TryCreate(Tab.Target, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0 ? uri : null;

    /// <summary>Gets the current diff as selectable text.</summary>
    public string DiffText { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the file selected for a separate read-only diff request.</summary>
    public ChangeViewModel? DiffFile { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the file contents without writing them automatically.</summary>
    public string Text
    {
        get;
        set
        {
            if (Set(ref field, value ?? string.Empty))
            {
                Raise(nameof(Dirty));
            }
        }
    } = string.Empty;

    /// <summary>Gets the resource state or actionable error.</summary>
    public string Status { get; private set => Set(ref field, value); } = "Load this resource to inspect it.";

    /// <summary>Gets the independent, explicitly started shell pane.</summary>
    public TerminalPaneViewModel? Terminal { get; private set => Set(ref field, value); }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask DisposeAsync() => new(CloseAsync());

    /// <summary>Loads content without starting a shell, opening a browser, or mutating a repository.</summary>
    /// <returns>The pending file read, if any.</returns>
    internal async Task LoadAsync()
    {
        if (Volatile.Read(ref _closed) != 0 || Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            return;
        }

        try
        {
            await LoadContentAsync();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Status = $"Cannot open {Tab.Target}. The file is missing, unavailable or unsupported. Restore it and choose Reload.";
        }
        finally
        {
            _ = Interlocked.Exchange(ref _busy, 0);
        }
    }

    /// <summary>Saves a reviewed file while checking that its original snapshot still matches disk.</summary>
    /// <returns>The pending write.</returns>
    internal async Task SaveAsync()
    {
        if (_original is null || _localRoot is null || !Dirty || Volatile.Read(ref _closed) != 0)
        {
            return;
        }

        if (ReadOnly)
        {
            Status = "The local host or file is read-only. Your edits are retained.";
            return;
        }

        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            return;
        }

        var saved = Text;
        var options = (EncodingName, LineEnding);
        try
        {
            _original = await WorkspaceFiles.WriteAsync(_localRoot, Tab.Target, _original, saved, options, () => !ReadOnly, _lifetime.Token);
            if (Text == saved && options == (EncodingName, LineEnding))
            {
                ResetDocument(_original);
            }

            Raise(nameof(Dirty));
            Status = Dirty ? "Saved. Newer edits are still pending." : "Saved.";
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Status = $"Save failed. Your edits are retained. {exception.Message}";
        }
        finally
        {
            _ = Interlocked.Exchange(ref _busy, 0);
        }
    }

    /// <summary>Discards local edits back to the loaded snapshot.</summary>
    internal void Revert()
    {
        if (Volatile.Read(ref _busy) != 0 || _original is null)
        {
            return;
        }

        ResetDocument(_original);
        Status = "Reverted to the loaded snapshot.";
    }

    /// <summary>Reads a selected file's diff without opening the conversation comparison.</summary>
    /// <returns>The read-only host request.</returns>
    internal async Task ReadDiffAsync()
    {
        if (!IsDiff || DiffFile is not { } file || Volatile.Read(ref _closed) != 0 || Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            return;
        }

        try
        {
            Status = "Reading changes…";
            var (text, error) = await Project.ReadWorkspaceDiffAsync(file.Path, _lifetime.Token);
            if (Volatile.Read(ref _closed) == 0 && DiffFile == file)
            {
                DiffText = text;
                Status = (error.Length, text.Length) switch
                {
                    (> 0, _) => error,
                    (_, 0) => "No changes in this file.",
                    _ => "Read-only diff.",
                };
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Status = $"Diff unavailable: {exception.Message}";
        }
        finally
        {
            _ = Interlocked.Exchange(ref _busy, 0);
        }
    }

    /// <summary>Stops reads and releases this tab's terminal session.</summary>
    /// <returns>The remote terminal cleanup.</returns>
    internal async Task CloseAsync()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }

        if (_local is not null)
        {
            _local.PropertyChanged -= OnPermissionChanged;
        }

        PluginRuntime.Changed -= OnPluginsChanged;
        RefreshPlugins();
        EndPreview();
        _timer.Stop();
        _timer.Tick -= OnRead;
        await _lifetime.CancelAsync();
        await _notebookShutdown;
        if (Terminal is { } terminal)
        {
            await terminal.CloseAsync();
        }

        _lifetime.Dispose();
    }

    /// <summary>Loads the appropriate resource with no implicit execution.</summary>
    /// <returns>The resource read.</returns>
    private async Task LoadContentAsync()
    {
        if (IsFile)
        {
            await LoadFileAsync();
            return;
        }

        if (IsTerminal)
        {
            LoadTerminal();
            return;
        }

        Status = Tab.Kind switch
        {
            "diff" => "Select a changed file to read its current diff. Repository actions remain in the project panel.",
            "url" => CanOpen ? "Review the address, then choose Open browser." : "Unavailable: enter an absolute HTTP or HTTPS address without credentials.",
            _ => "This resource kind is unavailable.",
        };
    }

    /// <summary>Reads a bounded local file without replacing unsaved edits.</summary>
    /// <returns>The file read.</returns>
    private async Task LoadFileAsync()
    {
        if (_localRoot is null)
        {
            Status = "This file is not available locally. Select a local project folder.";
            return;
        }

        if (Dirty)
        {
            Status = "Unsaved edits retained. Save or Revert before reloading.";
            return;
        }

        if (Binary)
        {
            EndPreview();
            Ready = true;
            Status = "Read-only preview · up to 16 MiB. Open to load this file.";
            return;
        }

        var document = await WorkspaceFiles.OpenAsync(_localRoot, Tab.Target, _lifetime.Token);
        if (Volatile.Read(ref _closed) != 0)
        {
            return;
        }

        _writable = WorkspaceFiles.CanWrite(_localRoot, Tab.Target);
        Raise(nameof(ReadOnly));
        Raise(nameof(CanInsertPluginSnippet));
        if (Dirty)
        {
            Status = "Newer edits retained. Revert before reloading.";
            return;
        }

        _original = document;
        ResetDocument(document);
        Ready = true;
        Status = Tab.Target;
    }

    /// <summary>Prepares an unstarted terminal pinned to the selected project location.</summary>
    private void LoadTerminal()
    {
        if (Terminal is not null)
        {
            return;
        }

        var deck = Project.PrepareTerminal(_draft);
        if (deck is null)
        {
            Status = Project.IsNone ? "Choose a project, then select + Terminal in its workspace." : "Select a host folder in Project, then retry the connection.";
            return;
        }

        deck.AddPane();
        Terminal = deck.Panes[0];
        _timer.Start();
        Status = $"Shell on {Project.Place?.HostName}  ·  {deck.Folder}";
    }

    /// <summary>Updates the editor when local node authority changes.</summary>
    /// <param name="sender">The local host.</param>
    /// <param name="args">Changed host property.</param>
    private void OnPermissionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (nameof(HostViewModel.IsOnline) or nameof(HostViewModel.AllowsLocalEdits)))
        {
            return;
        }

        Raise(nameof(ReadOnly));
        Raise(nameof(CanInsertPluginSnippet));
    }

    /// <summary>Reads output from an explicitly started shell.</summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">The tick.</param>
    private async void OnRead(object? sender, EventArgs args)
    {
        if (Volatile.Read(ref _closed) == 0 && Terminal is { } terminal)
        {
            await terminal.ReadAsync();
        }
    }
}
