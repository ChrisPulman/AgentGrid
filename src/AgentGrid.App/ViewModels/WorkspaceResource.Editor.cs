// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Plugins;
using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Exposes explicit editor actions while retaining the loaded disk version.</summary>
internal sealed partial class WorkspaceResource
{
    /// <summary>Preserves the loaded line-ending convention.</summary>
    private const string Preserve = "Preserve";

    /// <summary>Gets the supported encodings.</summary>
    public static string[] Encodings { get; } = ["UTF-8", "UTF-8 BOM", "UTF-16 LE", "UTF-16 BE"];

    /// <summary>Gets the supported line-ending choices.</summary>
    public static string[] Endings { get; } = [Preserve, "LF", "CRLF", "CR"];

    /// <summary>Gets or sets the encoding for the next explicit save.</summary>
    public string EncodingName
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(Dirty));
            }
        }
    } = Encodings[0];

    /// <summary>Gets or sets the line endings for the next explicit save.</summary>
    public string LineEnding
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(Dirty));
            }
        }
    } = Preserve;

    /// <summary>Gets the current encoding and line-ending description.</summary>
    public string DiskFormat => _original is null ? string.Empty : $"{_original.Encoding}  ·  {_original.Endings}";

    /// <summary>Gets or sets a value indicating whether the save options are expanded.</summary>
    public bool OptionsVisible { get; set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the committed lines are shown.</summary>
    public bool ShowingBlame { get; private set => Set(ref field, value); }

    /// <summary>Gets the last explicit blame result.</summary>
    public string Blame { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the active plugin language label for this text document.</summary>
    public string PluginLanguage => EditorPlugin?.Language ?? string.Empty;

    /// <summary>Gets whether an active plugin supplies a literal snippet for this text document.</summary>
    public bool HasPluginSnippet => EditorPlugin is { Snippet.Length: > 0 };

    /// <summary>Gets whether the user can append the currently authorized snippet.</summary>
    public bool CanInsertPluginSnippet => Ready && !ReadOnly && HasPluginSnippet;

    /// <summary>Gets the first active contribution matching this text file's extension.</summary>
    private PluginManifest? EditorPlugin => Volatile.Read(ref _closed) == 0 && EditableText
        ? Array.Find(_plugins(), plugin => string.Equals(plugin.Extension, Path.GetExtension(Tab.Target), StringComparison.OrdinalIgnoreCase))
        : null;

    /// <summary>Appends the current plugin's literal snippet as an unsaved edit after explicit user action.</summary>
    internal void InsertPluginSnippet()
    {
        if (!Ready || ReadOnly || Volatile.Read(ref _closed) != 0 || Volatile.Read(ref _busy) != 0 || EditorPlugin is not { Snippet.Length: > 0 } plugin)
        {
            return;
        }

        EndPreview();
        ShowingBlame = false;
        Text += plugin.Snippet;
        Status = "Plugin snippet appended. Review your edits before saving.";
    }

    /// <summary>Invalidates editor contributions when plugins are activated or revoked.</summary>
    internal void RefreshPlugins()
    {
        Raise(nameof(PluginLanguage));
        Raise(nameof(HasPluginSnippet));
        Raise(nameof(CanInsertPluginSnippet));
    }

    /// <summary>Updates a tab after a successful move.</summary>
    /// <param name="path">The new project-relative location.</param>
    internal void Relocate(string path)
    {
        _original = _original?.Relocate(path);
        EndPreview();
        Tab = Tab with { Target = path };
        RefreshPlugins();
        Raise(nameof(Binary));
        Raise(nameof(EditableText));
        Raise(nameof(UsesBrowser));
        Raise(nameof(CanPreview));
        Raise(nameof(Table));
        Raise(nameof(PreviewLabel));
        ShowingBlame = false;
        Status = path;
    }

    /// <summary>Formats the buffer without saving it.</summary>
    /// <returns>The buffer update.</returns>
    internal async Task FormatAsync()
    {
        if (ReadOnly || !Ready || Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            return;
        }

        try
        {
            ShowingBlame = false;
            var snapshot = Text;
            Status = "Formatting…";
            var formatted = await WorkspaceFiles.FormatAsync(Tab.Target, snapshot, _lifetime.Token);
            if (Text != snapshot || ReadOnly)
            {
                Status = "Formatting discarded because the buffer or permissions changed.";
                return;
            }

            Text = formatted;
            Status = Dirty ? "Review formatting before saving." : "Already formatted.";
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Status = $"Formatting failed. {error.Message}";
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    /// <summary>Shows committed line attribution without replacing the editor buffer.</summary>
    /// <returns>The history lookup.</returns>
    internal async Task ToggleBlameAsync()
    {
        if (ShowingBlame)
        {
            ShowingBlame = false;
            Status = Tab.Target;
            return;
        }

        if (_localRoot is null || !Ready || Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            return;
        }

        try
        {
            Blame = await WorkspaceFiles.BlameAsync(_localRoot, Tab.Target, _lifetime.Token);
            ShowingBlame = true;
            Status = "Lines on disk · choose Blame again to return to your edits.";
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Status = $"Cannot read line history. {error.Message}";
        }
        finally
        {
            _ = Interlocked.Exchange(ref _busy, 0);
        }
    }

    /// <summary>Resets both text and pending conversion choices.</summary>
    /// <param name="document">The disk snapshot.</param>
    private void ResetDocument(WorkspaceDocument document)
    {
        EndPreview();
        EncodingName = document.Encoding;
        LineEnding = Preserve;
        Text = document.Text;
        ShowingBlame = false;
        Raise(nameof(Dirty));
        Raise(nameof(DiskFormat));
    }

    /// <summary>Refreshes editor bindings after the active plugin snapshot changes.</summary>
    /// <param name="sender">The runtime publisher.</param>
    /// <param name="args">The snapshot notification.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private void OnPluginsChanged(object? sender, EventArgs args) => RefreshPlugins();
}
