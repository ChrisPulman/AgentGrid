// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Previews and searches explicitly retained session imports.</summary>
internal sealed class SessionLibraryViewModel : ViewModel
{
    /// <summary>The longest supported local retention period.</summary>
    private const int MaximumRetentionDays = 365;

    /// <summary>The available configured accounts.</summary>
    private readonly Func<NodeViewModel[]> _accounts;

    /// <summary>The clock for local retention expiry.</summary>
    private readonly TimeProvider _clock;

    /// <summary>Unsent text scoped to the import's original account, host, project and session.</summary>
    private readonly Dictionary<string, string> _drafts = [with(StringComparer.Ordinal)];

    /// <summary>The selected project.</summary>
    private readonly Func<Guid> _project;

    /// <summary>Persists only approved retained records.</summary>
    private readonly Action<ImportedSession[]> _save;

    /// <summary>Resumes through the original paired account.</summary>
    private readonly Func<ImportedSession, string, Task<string>> _resume;

    /// <summary>The locally retained records.</summary>
    private ImportedSession[] _retained;

    /// <summary>The current preview, separate from retained records.</summary>
    private ImportedSession[]? _preview;

    /// <summary>The active import lifetime.</summary>
    private CancellationTokenSource? _previewStop;

    /// <summary>Initializes a new instance of the <see cref="SessionLibraryViewModel"/> class.</summary>
    /// <param name="retained">Previously approved records.</param>
    /// <param name="accounts">The configured accounts.</param>
    /// <param name="project">The selected project.</param>
    /// <param name="save">Saves reviewed records.</param>
    /// <param name="clock">The retention clock.</param>
    /// <param name="resume">Starts an explicitly requested native resume.</param>
    public SessionLibraryViewModel(
        ImportedSession[] retained,
        Func<NodeViewModel[]> accounts,
        Func<Guid> project,
        Action<ImportedSession[]> save,
        TimeProvider clock,
        Func<ImportedSession, string, Task<string>> resume)
    {
        _accounts = accounts;
        _clock = clock;
        _save = save;
        _resume = resume;
        _project = project;
        _retained = retained;
        RefreshAccounts();
        RefreshResults();
    }

    /// <summary>Gets the current Master project context for the next preview.</summary>
    public ProjectListViewModel? Projects { get; init; }

    /// <summary>Gets a value indicating whether any supported accounts are configured.</summary>
    public bool HasAccounts => Accounts.Length > 0;

    /// <summary>Gets a value indicating whether an account and source are ready for preview.</summary>
    public bool CanPreview => Account is not null && !string.IsNullOrWhiteSpace(Source);

    /// <summary>Gets accounts from all paired computers.</summary>
    public NodeViewModel[] Accounts { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the original account for an exported source.</summary>
    public NodeViewModel? Account
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            InvalidatePreview();
            Raise(nameof(CanPreview));
        }
    }

    /// <summary>Gets or sets a JSONL file, history root or Git worktree on this computer.</summary>
    public string Source
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            InvalidatePreview();
            Raise(nameof(CanPreview));
        }
    } = string.Empty;

    /// <summary>Gets or sets the literal full-text query.</summary>
    public string Search
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            ApprovesRetention = false;
            RefreshResults();
        }
    } = string.Empty;

    /// <summary>Gets the filtered preview or retained records.</summary>
    public ObservableCollection<ImportedSession> Results { get; } = [];

    /// <summary>Gets or sets the selected import.</summary>
    public ImportedSession? Selected
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            ApprovesDeletion = false;
            Raise(nameof(Prompt));
            Raise(nameof(CanSend));
            Raise(nameof(CanResume));
            Raise(nameof(CanDelete));
            Raise(nameof(HasSelection));
        }
    }

    /// <summary>Gets whether the selected import belongs to a project and supplies a native session.</summary>
    public bool CanResume => Selected is { HasNativeSession: true } item && item.ProjectId != Guid.Empty;

    /// <summary>Gets whether the user is reviewing a source before retention.</summary>
    public bool IsPreview => _preview is { Length: > 0 };

    /// <summary>Gets whether the selected record is a retained Master copy.</summary>
    public bool CanDelete => _preview is null && Selected is not null;

    /// <summary>Gets whether a transcript is selected.</summary>
    public bool HasSelection => Selected is not null;

    /// <summary>Gets whether the selected native session has its own draft.</summary>
    public bool CanSend => CanResume && !IsBusy && !string.IsNullOrWhiteSpace(Prompt);

    /// <summary>Gets whether the pending operation can be cancelled.</summary>
    public bool IsReading => _previewStop is not null;

    /// <summary>Gets whether the library is displaying a preview, including an empty result.</summary>
    public bool HasPreview => _preview is not null;

    /// <summary>Gets the scope of the current search.</summary>
    public string ResultSummary => HasPreview
        ? $"Preview · {Results.Count} of {_preview!.Length} shown"
        : $"Retained sessions · {Results.Count} shown";

    /// <summary>Gets the full batch covered by retention consent, including filtered rows.</summary>
    public string RetentionScope => _preview?.Length == 1
        ? "Keep this import on this Master"
        : $"Keep all {_preview?.Length} imports on this Master, including hidden results";

    /// <summary>Gets or sets the follow-up sent only by the Resume button.</summary>
    public string Prompt
    {
        get => Selected is { } item && _drafts.TryGetValue(item.Id, out var text) ? text : string.Empty;
        set
        {
            if (Selected is not { } item)
            {
                return;
            }

            if (string.IsNullOrEmpty(value))
            {
                _ = _drafts.Remove(item.Id);
            }
            else
            {
                _drafts[item.Id] = value;
            }

            Raise(nameof(Prompt));
            Raise(nameof(CanSend));
        }
    }

    /// <summary>Gets or sets approval to retain this preview locally.</summary>
    public bool ApprovesRetention { get; set => Set(ref field, value); }

    /// <summary>Gets or sets approval to remove the selected retained copy.</summary>
    public bool ApprovesDeletion { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the retention period in days.</summary>
    public int RetentionDays
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                ApprovesRetention = false;
            }
        }
    } = 30;

    /// <summary>Gets whether a preview or provider start is running.</summary>
    public bool IsBusy
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(CanSend));
            }
        }
    }

    /// <summary>Gets the current result and recovery guidance.</summary>
    public string Status { get; private set => Set(ref field, value); } =
        "Preview reads only user and assistant messages. Nothing is retained until you approve it.";

    /// <summary>Refreshes account choices without scanning provider histories.</summary>
    internal void RefreshAccounts()
    {
        var accounts = _accounts();
        if (accounts.AsSpan().SequenceEqual(Accounts))
        {
            return;
        }

        var previous = Account;
        var firstLoad = !HasAccounts;
        Accounts = accounts;
        Raise(nameof(HasAccounts));
        Account = firstLoad && HasAccounts ? Accounts[0] : Array.Find(Accounts, node =>
            node.HostId == previous?.HostId && node.InstallationId == previous.InstallationId && node.Agent.Kind == previous.Agent.Kind);
    }

    /// <summary>Reads an explicit source without writing it or retaining the preview.</summary>
    /// <returns>The preview operation.</returns>
    internal async Task PreviewAsync()
    {
        if (IsBusy || Account is not { } account || string.IsNullOrWhiteSpace(Source))
        {
            Status = "Choose the original account and a source path first.";
            return;
        }

        IsBusy = true;
        ApprovesRetention = false;
        using var stop = new CancellationTokenSource();
        _previewStop = stop;
        Raise(nameof(IsReading));
        Status = "Reading the selected source…";
        var origin = new SessionImportOrigin(account.Agent.Kind, account.HostId, account.InstallationId, account.Name, _project());
        try
        {
            var preview = await SessionImporter.PreviewAsync(Source, origin, stop.Token);
            stop.Token.ThrowIfCancellationRequested();
            ApprovesRetention = false;
            _preview = preview;
            RefreshResults();
            Status = preview.Length == 0
                ? "No supported conversations found. Choose a Claude Code or Codex JSONL file, history folder or Git worktree."
                : "Preview only. Review each import before keeping it or resuming a session.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
            or OperationCanceledException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            _preview = null;
            RefreshResults();
            Status = $"The preview was not imported. {exception.Message}";
        }
        finally
        {
            _previewStop = null;
            Raise(nameof(IsReading));
            IsBusy = false;
        }
    }

    /// <summary>Discards a preview without affecting source files or the retained library.</summary>
    internal void CancelPreview()
    {
        if (IsBusy && !IsReading)
        {
            return;
        }

        _previewStop?.Cancel();
        _preview = null;
        ApprovesRetention = false;
        RefreshResults();
        Status = "Showing retained sessions. Preview content was discarded.";
    }

    /// <summary>Retains a reviewed preview with a fixed expiry and stable deduplication keys.</summary>
    internal void Retain()
    {
        if (IsBusy || !ApprovesRetention || _preview is not { Length: > 0 } preview || RetentionDays is < 1 or > MaximumRetentionDays)
        {
            Status = "Review a preview, choose 1 to 365 days and approve local retention first.";
            return;
        }

        if (preview[0].ProjectId != _project())
        {
            ApprovesRetention = false;
            Status = "The project changed. Preview the source again before retaining it.";
            return;
        }

        StorePreview(preview);
    }

    /// <summary>Removes only the reviewed Master copy, leaving the CLI and worktree untouched.</summary>
    internal void DeleteSelected()
    {
        if (IsBusy || _preview is not null || !ApprovesDeletion || Selected is not { } item || !Array.Exists(_retained, value => value.Id == item.Id))
        {
            Status = "Select a retained import and approve deleting its Master copy.";
            return;
        }

        if (!TrySave(Array.FindAll(_retained, value => value.Id != item.Id)))
        {
            return;
        }

        _preview = null;
        ApprovesDeletion = false;
        RefreshResults();
        Status = "The retained Master copy was deleted. The original provider history and worktree remain available.";
    }

    /// <summary>Resumes on the original account only after an explicit follow-up.</summary>
    /// <returns>The provider start operation.</returns>
    internal async Task ResumeAsync()
    {
        if (IsBusy || Selected is not { HasNativeSession: true } item || string.IsNullOrWhiteSpace(Prompt))
        {
            Status = "Select a native session and enter a follow-up before resuming.";
            return;
        }

        IsBusy = true;
        try
        {
            Status = await _resume(item, Prompt);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Status = $"The session was not resumed. {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Removes only the draft accepted by the original host.</summary>
    /// <param name="id">Submitted import identity.</param>
    /// <param name="prompt">Submitted follow-up.</param>
    internal void ClearSubmittedDraft(string id, string prompt)
    {
        if (!_drafts.TryGetValue(id, out var current) || current != prompt)
        {
            return;
        }

        _ = _drafts.Remove(id);
        if (Selected?.Id != id)
        {
            return;
        }

        Raise(nameof(Prompt));
        Raise(nameof(CanSend));
    }

    /// <summary>Merges the reviewed batch into local history.</summary>
    /// <param name="preview">Approved imports.</param>
    private void StorePreview(ImportedSession[] preview)
    {
        var items = new Dictionary<string, ImportedSession>(StringComparer.Ordinal);
        foreach (var item in _retained)
        {
            items[item.Id] = item;
        }

        foreach (var item in preview)
        {
            items[item.Id] = item with { RetainedUntil = _clock.GetUtcNow().AddDays(RetentionDays) };
        }

        if (items.Count > 200)
        {
            Status = "The local library holds at most 200 imports. Delete older imports before retaining more.";
            return;
        }

        if (!TrySave([.. items.Values]))
        {
            return;
        }

        _preview = null;
        ApprovesRetention = false;
        RefreshResults();
        Status = "The reviewed imports were retained locally. Reimport updates the same session without duplicates.";
    }

    /// <summary>Discards stale consent when the source or original account changes.</summary>
    private void InvalidatePreview()
    {
        if (HasPreview || IsReading)
        {
            CancelPreview();
        }
    }

    /// <summary>Forgets drafts only when their imports leave both the preview and library.</summary>
    private void PruneDrafts()
    {
        foreach (var id in _drafts.Keys)
        {
            if (!Array.Exists(_retained, item => item.Id == id) && !Array.Exists(_preview ?? [], item => item.Id == id))
            {
                _ = _drafts.Remove(id);
            }
        }
    }

    /// <summary>Applies literal full-text search and drops expired records from view.</summary>
    private void RefreshResults()
    {
        var selected = Selected?.Id;
        RemoveExpired();
        PruneDrafts();
        Results.Clear();
        foreach (var item in _preview ?? _retained)
        {
            if ((_preview is not null || item.RetainedUntil > _clock.GetUtcNow()) && item.Matches(Search.Trim()))
            {
                Results.Add(item);
            }
        }

        Selected = FindResult(selected);
        Raise(nameof(ResultSummary));
        Raise(nameof(RetentionScope));
        Raise(nameof(HasPreview));
        Raise(nameof(IsPreview));
        Raise(nameof(CanDelete));
    }

    /// <summary>Removes expired records from the persisted Master library.</summary>
    private void RemoveExpired()
    {
        var valid = Array.FindAll(_retained, item => item.RetainedUntil > _clock.GetUtcNow());
        if (valid.Length == _retained.Length)
        {
            return;
        }

        _ = TrySave(valid);
    }

    /// <summary>Publishes retained records only when the private Master file was saved.</summary>
    /// <param name="records">The reviewed records.</param>
    /// <returns>Whether persistence succeeded.</returns>
    private bool TrySave(ImportedSession[] records)
    {
        try
        {
            _save(records);
            _retained = records;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = $"The Master copy could not be saved. The preview remains available. {exception.Message}";
            return false;
        }
    }

    /// <summary>Keeps selection on an import after filtering, or selects the first result.</summary>
    /// <param name="id">The previously selected identifier.</param>
    /// <returns>The matching record or first result.</returns>
    private ImportedSession? FindResult(string? id)
    {
        foreach (var item in Results)
        {
            if (item.Id == id)
            {
                return item;
            }
        }

        return Results.Count > 0 ? Results[0] : null;
    }
}
