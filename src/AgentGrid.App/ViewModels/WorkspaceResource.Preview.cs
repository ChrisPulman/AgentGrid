// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Owns a user-requested preview and its limited lifetime.</summary>
internal sealed partial class WorkspaceResource
{
    /// <summary>Jupyter notebook file suffix.</summary>
    private const string NotebookExtension = ".IPYNB";

    /// <summary>The active browser snapshot, if any.</summary>
    private MediaPreview? _media;

    /// <summary>Outstanding shutdown of a dismissed notebook.</summary>
    private Task _notebookShutdown = Task.CompletedTask;

    /// <summary>Gets whether this resource is preview-only.</summary>
    public bool Binary => IsFile && WorkspaceFiles.IsBinaryPreview(Tab.Target);

    /// <summary>Gets whether the editor is available for this resource.</summary>
    public bool EditableText => IsFile && !Binary;

    /// <summary>Gets whether the system browser handles playback or PDF display.</summary>
    public bool UsesBrowser => Binary && Extension is ".MP4" or ".WEBM" or ".MP3" or ".WAV" or ".OGG" or ".PDF";

    /// <summary>Gets whether a native preview is available.</summary>
    public bool CanPreview => (Binary && !UsesBrowser) || Table || Extension is ".MD" or ".MARKDOWN" or ".MMD" or ".MERMAID" or ".HTML" or ".HTM" or NotebookExtension;

    /// <summary>Gets whether this file contains delimited records.</summary>
    public bool Table => Extension is ".CSV" or ".TSV";

    /// <summary>Gets the preview action for the current file type.</summary>
    public string PreviewLabel => (Previewing, Binary, Table) switch
    {
        (true, true, _) => "Close preview",
        (true, _, _) => "Source",
        (_, _, true) => "Edit table",
        _ when Extension == NotebookExtension => "Notebook",
        _ => "Preview",
    };

    /// <summary>Gets whether a native preview is displayed.</summary>
    public bool Previewing { get; private set => Set(ref field, value); }

    /// <summary>Gets the current rendered document source.</summary>
    public WorkspaceResource? PreviewSource => Previewing ? this : null;

    /// <summary>Gets the reviewed notebook, if open.</summary>
    internal NotebookPane? Notebook { get; private set; }

    /// <summary>Gets the active image snapshot.</summary>
    internal byte[] ImageBytes { get; private set; } = [];

    /// <summary>Gets the normalized format.</summary>
    internal string Extension => Path.GetExtension(Tab.Target).ToUpperInvariant();

    /// <summary>Loads only on explicit user request and toggles the document preview.</summary>
    /// <returns>The preview operation.</returns>
    internal async Task PreviewAsync()
    {
        if (!CanPreview || !Ready || Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            return;
        }

        try
        {
            if (Previewing)
            {
                EndPreview();
                return;
            }

            if (Binary)
            {
                ImageBytes = await WorkspaceFiles.ReadPreviewAsync(_localRoot!, Tab.Target, _lifetime.Token);
                _lifetime.Token.ThrowIfCancellationRequested();
            }

            if (Extension == NotebookExtension)
            {
                await _notebookShutdown;
                _lifetime.Token.ThrowIfCancellationRequested();
                if (Project.NotebookOwner is not { } master)
                {
                    Status = "Open the project in the Master to review notebooks.";
                    return;
                }

                Notebook = new(this, master);
            }

            ShowingBlame = false;
            Previewing = true;
            Status = Tab.Target;
            Raise(nameof(PreviewLabel));
            Raise(nameof(PreviewSource));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Status = $"Preview unavailable. {error.Message}";
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    /// <summary>Opens a bounded local snapshot only after explicit approval.</summary>
    /// <param name="launch">The system browser launcher.</param>
    /// <returns>The launch operation.</returns>
    internal async Task PlayAsync(Func<Uri, Task<bool>> launch)
    {
        if (!UsesBrowser || !Ready || Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            return;
        }

        try
        {
            EndPreview();
            var bytes = await WorkspaceFiles.ReadPreviewAsync(_localRoot!, Tab.Target, _lifetime.Token);
            _lifetime.Token.ThrowIfCancellationRequested();
            _media = MediaPreview.Start(Tab.Target, bytes);
            if (!await launch(_media.Address))
            {
                EndPreview();
                Status = "The system browser could not open the preview.";
                return;
            }

            Status = "Local preview available for 15 minutes or until you close this tab.";
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            EndPreview();
            Status = $"Browser preview unavailable. {error.Message}";
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    /// <summary>Releases local playback and the visible snapshot.</summary>
    private void EndPreview()
    {
        if (Notebook is { } notebook)
        {
            _notebookShutdown = notebook.CloseAsync();
            Notebook = null;
        }

        _media?.Dispose();
        _media = null;
        ImageBytes = [];
        Previewing = false;
        Raise(nameof(PreviewSource));
        Raise(nameof(PreviewLabel));
    }
}
