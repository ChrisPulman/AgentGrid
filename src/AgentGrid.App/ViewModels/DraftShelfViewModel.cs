// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.App.Services;
using AgentGrid.Core.Security;

namespace AgentGrid.App.ViewModels;

/// <summary>Stores a bounded shelf of drafts chosen explicitly by the user.</summary>
internal sealed class DraftShelfViewModel : ViewModel
{
    /// <summary>The maximum retained drafts.</summary>
    private const int MaximumDrafts = 12;

    /// <summary>The number of days after creation that a draft expires.</summary>
    private const int RetentionDays = -7;

    /// <summary>The maximum file bytes retained in one draft.</summary>
    private const int MaximumFileBytes = 16 * 1024 * 1024;

    /// <summary>The aggregate file bytes retained or restored in one draft.</summary>
    private const int MaximumDraftBytes = 32 * 1024 * 1024;

    /// <summary>The maximum file count in one retained draft.</summary>
    private const int MaximumFiles = 32;

    /// <summary>The maximum bytes of shelf metadata.</summary>
    private const int MaximumMetadataBytes = 1024 * 1024;

    /// <summary>The maximum prompt length retained in one draft.</summary>
    private const int MaximumPromptLength = 64 * 1024;

    /// <summary>The composer that receives restored drafts.</summary>
    private readonly ComposerViewModel _composer;

    /// <summary>The private shelf directory.</summary>
    private readonly string _folder;

    /// <summary>The retention clock.</summary>
    private readonly TimeProvider _clock;

    /// <summary>Whether unreadable metadata must remain untouched.</summary>
    private bool _canSave = true;

    /// <summary>Initializes a new instance of the <see cref="DraftShelfViewModel"/> class.</summary>
    /// <param name="folder">The private composer directory.</param>
    /// <param name="composer">The composer.</param>
    /// <param name="clock">The retention clock.</param>
    public DraftShelfViewModel(string folder, ComposerViewModel composer, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _folder = Path.Combine(folder, "drafts");
        _composer = composer;
        PrivateFile.CreateFolder(_folder);
        Reload();
    }

    /// <summary>Gets the retained drafts.</summary>
    public ComposerDraft[] Items { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the selected draft.</summary>
    public ComposerDraft? Selected { get; set => Set(ref field, value); }

    /// <summary>Gets feedback for the most recent operation.</summary>
    public string Status { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Keeps the current draft before clearing the composer.</summary>
    internal void Stash()
    {
        try
        {
            Refresh();
            if (!_composer.HasDraft)
            {
                Status = "Write a prompt or attach a file before stashing.";
                return;
            }

            SaveCurrent();
            _composer.Clear();
            Status = "Draft stashed on this computer for seven days.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            Status = exception.Message;
        }
    }

    /// <summary>Restores a selected draft, retaining any current work first.</summary>
    /// <exception cref="IOException">The selected draft cannot be restored.</exception>
    internal void Restore()
    {
        try
        {
            Refresh();
            if (Selected is not { } draft)
            {
                Status = "Select a draft to restore.";
                return;
            }

            var files = ReadDraftFiles(draft);

            if (_composer.HasDraft)
            {
                SaveCurrent();
            }

            _composer.Clear();
            _composer.Prompt = draft.Prompt;
            _composer.AsText = draft.AsText && _composer.IsSlashCommand;
            _composer.IsGoal = draft.IsGoal;
            _composer.Budget.Show(draft.Budget);
            foreach (var file in files)
            {
                _composer.AddDraftFile(file.Path, file.Content);
            }

            Status = "Draft restored. Review it and select Start, Steer or Queue to send.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            Status = exception.Message;
        }
    }

    /// <summary>Deletes selected draft metadata and its private file copies.</summary>
    internal void Delete()
    {
        try
        {
            DeleteSelected();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            Status = $"The draft could not be fully deleted. {exception.Message}";
        }
    }

    /// <summary>Refreshes the shelf and purges expired entries before user operations.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Refresh() => Reload();

    /// <summary>Enforces the aggregate snapshot limit.</summary>
    /// <param name="current">The bytes already retained.</param>
    /// <param name="length">The next snapshot size.</param>
    /// <returns>The accumulated bytes.</returns>
    /// <exception cref="IOException">The draft exceeds its aggregate limit.</exception>
    private static long AddFileBytes(long current, int length)
    {
        var total = current + length;
        return total <= MaximumDraftBytes ? total : throw new IOException("Draft files exceed the 32 MB combined limit. The current draft is preserved.");
    }

    /// <summary>Checks metadata and snapshots every retained file before replacing current work.</summary>
    /// <param name="draft">The selected draft.</param>
    /// <returns>The bounded snapshots.</returns>
    /// <exception cref="IOException">A retained file is invalid or exceeds its limit.</exception>
    private List<(string Path, byte[] Content)> ReadDraftFiles(ComposerDraft draft)
    {
        ValidateDraft(draft);
        var snapshots = new List<(string Path, byte[] Content)>();
        long total = 0;
        foreach (var file in draft.Files)
        {
            var path = SafeFile(draft.Id, file);
            var content = LocalFileSnapshot.Read(path, MaximumFileBytes);
            total = AddFileBytes(total, content.Length);
            snapshots.Add((path, content));
        }

        return snapshots;
    }

    /// <summary>Removes the selected entry and its retained copies.</summary>
    private void DeleteSelected()
    {
        if (Selected is not { } selected)
        {
            return;
        }

        foreach (var file in selected.Files)
        {
            File.Delete(SafeFile(selected.Id, file));
        }

        Items = Array.FindAll(Items, item => item.Id != selected.Id);
        Selected = null;
        Save();
        Status = "Draft deleted.";
    }

    /// <summary>Copies files before publishing metadata or changing the composer.</summary>
    /// <exception cref="InvalidOperationException">The shelf is full.</exception>
    /// <exception cref="IOException">A file exceeds the limit or cannot be copied.</exception>
    private void SaveCurrent()
    {
        _composer.ValidateSecrets();
        if (Items.Length >= MaximumDrafts)
        {
            throw new InvalidOperationException("The shelf holds twelve drafts. Delete one before stashing another.");
        }

        var id = Guid.NewGuid();
        var files = new List<string>();
        try
        {
            CaptureFiles(id, files);
            var draft = new ComposerDraft(id, _clock.GetUtcNow(), _composer.GetPrompt(), [.. files], _composer.IsGoal, _composer.Budget.Read()) { AsText = _composer.AsText };
            ValidateDraft(draft);
            var previous = Items;
            Items = [draft, .. Items];
            try
            {
                Save();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
            {
                Items = previous;
                throw;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            foreach (var file in files)
            {
                File.Delete(SafeFile(id, file));
            }

            throw;
        }
    }

    /// <summary>Reads a bounded snapshot of each selected file.</summary>
    /// <param name="id">The draft being prepared.</param>
    /// <param name="files">The copies already created.</param>
    /// <exception cref="IOException">A file exceeds the local retention limit.</exception>
    private void CaptureFiles(Guid id, List<string> files)
    {
        if (_composer.Attachments.Count > MaximumFiles)
        {
            throw new IOException("A draft can retain up to 32 files. The current draft is preserved.");
        }

        long total = 0;
        foreach (var attachment in _composer.Attachments)
        {
            var content = LocalFileSnapshot.Read(attachment.FilePath, MaximumFileBytes);
            total = AddFileBytes(total, content.Length);
            var name = $"{files.Count}-{attachment.Name}";
            PrivateFile.Write(SafeFile(id, name), content);
            files.Add(name);
        }
    }

    /// <summary>Loads drafts still inside the retention period.</summary>
    /// <exception cref="InvalidDataException">The metadata is incomplete.</exception>
    private void Reload()
    {
        var path = Path.Combine(_folder, "drafts.json");
        if (!File.Exists(path))
        {
            Items = [];
            Selected = null;
            _canSave = true;
            return;
        }

        try
        {
            var selected = Selected?.Id;
            var loaded = JsonSerializer.Deserialize(LocalFileSnapshot.Read(path, MaximumMetadataBytes), ComposerDraftJson.Default.ComposerDraftArray)
                ?? throw new InvalidDataException("The draft shelf contains no entry list.");
            ValidateShelf(loaded);
            Items = loaded;
            Selected = Array.Find(Items, item => item.Id == selected);
            _canSave = true;
            foreach (var draft in Array.FindAll(Items, item => item.Created < _clock.GetUtcNow().AddDays(RetentionDays)))
            {
                Selected = draft;
                Delete();
            }
        }
        catch (Exception exception) when (exception is IOException or JsonException or ArgumentException or InvalidDataException)
        {
            Items = [];
            Selected = null;
            _canSave = false;
            Status = "Drafts could not be loaded. The saved shelf has been preserved.";
        }
    }

    /// <summary>Writes private metadata atomically.</summary>
    /// <exception cref="InvalidDataException">The encoded shelf exceeds the metadata limit.</exception>
    /// <exception cref="InvalidOperationException">Unreadable metadata is retained for recovery.</exception>
    private void Save()
    {
        if (!_canSave)
        {
            throw new InvalidOperationException("The saved shelf is unreadable. The current draft and saved metadata are preserved for recovery.");
        }

        var content = JsonSerializer.SerializeToUtf8Bytes(Items, ComposerDraftJson.Default.ComposerDraftArray);
        if (content.Length > MaximumMetadataBytes)
        {
            throw new InvalidDataException("The draft shelf exceeds its metadata limit. The current draft is preserved.");
        }

        PrivateFile.Write(Path.Combine(_folder, "drafts.json"), content);
    }

    /// <summary>Checks metadata shape before exposing entries to view bindings.</summary>
    /// <param name="drafts">The deserialized entries.</param>
    /// <exception cref="InvalidDataException">The shelf exceeds its count limit or repeats an identity.</exception>
    private void ValidateShelf(ComposerDraft[] drafts)
    {
        if (drafts.Length > MaximumDrafts)
        {
            throw new InvalidDataException("The draft shelf exceeds its entry limit.");
        }

        var ids = new HashSet<Guid>();
        foreach (var draft in drafts)
        {
            ValidateDraft(draft);
            if (!ids.Add(draft.Id))
            {
                throw new InvalidDataException("The draft shelf repeats an entry identity.");
            }
        }
    }

    /// <summary>Checks fields and file names supplied by retained JSON.</summary>
    /// <param name="draft">The retained entry.</param>
    /// <exception cref="InvalidDataException">The entry is incomplete or exceeds its limits.</exception>
    private void ValidateDraft(ComposerDraft? draft)
    {
        if (draft is null || draft.Id == Guid.Empty || draft.Created == default || draft.Prompt is null || draft.Files is null)
        {
            throw new InvalidDataException("The draft shelf contains an incomplete entry.");
        }

        if (draft.Prompt.Length > MaximumPromptLength || draft.Files.Length > MaximumFiles)
        {
            throw new InvalidDataException("The draft entry exceeds its text or file count limit.");
        }

        ValidateDraftFiles(draft);
    }

    /// <summary>Checks retained file names before any file operation.</summary>
    /// <param name="draft">The validated entry.</param>
    /// <exception cref="InvalidDataException">A retained file name is repeated.</exception>
    private void ValidateDraftFiles(ComposerDraft draft)
    {
        var names = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var file in draft.Files)
        {
            _ = SafeFile(draft.Id, file);
            if (!names.Add(file))
            {
                throw new InvalidDataException("The draft entry repeats a file name.");
            }
        }
    }

    /// <summary>Checks local file names before resolving a draft copy.</summary>
    /// <param name="id">The draft.</param>
    /// <param name="file">The file name.</param>
    /// <returns>The private absolute path.</returns>
    /// <exception cref="IOException">A file name leaves the private folder.</exception>
    private string SafeFile(Guid id, string? file)
    {
        if (string.IsNullOrEmpty(file) || file != Path.GetFileName(file) || file.Contains(':', StringComparison.Ordinal))
        {
            throw new IOException("The draft contains an invalid file name.");
        }

        return Path.Combine(_folder, $"{id:N}-{file}");
    }
}
