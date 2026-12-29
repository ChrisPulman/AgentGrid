// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Plugins;

namespace AgentGrid.App.ViewModels;

/// <summary>Separates source inspection from explicit approval and immediate activation.</summary>
internal sealed partial class PluginsViewModel : ViewModel, IDisposable
{
    /// <summary>Catalog source index.</summary>
    private const int CatalogMode = 2;

    /// <summary>Private profile storage.</summary>
    private readonly PluginStore _store;

    /// <summary>Refreshes the live contributions.</summary>
    private readonly Action _refresh;

    /// <summary>Stops pending source reads on close.</summary>
    private readonly CancellationTokenSource _ending = new();

    /// <summary>Reviewed catalog snapshot.</summary>
    private readonly Dictionary<string, PluginCatalog> _catalog = [with(StringComparer.Ordinal)];

    /// <summary>Installed plugins, indexed by identity.</summary>
    private SortedDictionary<string, PluginPackage> _active;

    /// <summary>The exact manifest awaiting acceptance.</summary>
    private PluginPackage? _pending;

    /// <summary>Whether the dialog has closed.</summary>
    private bool _closed;

    /// <summary>Initializes a new instance of the <see cref="PluginsViewModel"/> class.</summary>
    internal PluginsViewModel()
        : this(PluginRuntime.Store, PluginRuntime.Refresh)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PluginsViewModel"/> class.</summary>
    /// <param name="store">The private installation store.</param>
    /// <param name="refresh">Rebuilds the live contributions.</param>
    internal PluginsViewModel(PluginStore store, Action refresh)
    {
        _store = store;
        _refresh = refresh;
        _active = store.Load();
        Installed = [.. _active.Keys];
        if (store.Failures > 0)
        {
            Status = $"Skipped {store.Failures} damaged or incompatible plugin records.";
        }
    }

    /// <summary>Gets or sets the installation source.</summary>
    public int Mode
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Pending(null);
            Location = string.Empty;
            Commit = string.Empty;
            ClearEntries();
            Raise(nameof(IsGit));
            Raise(nameof(IsCatalog));
            Raise(nameof(IsLocal));
        }
    }

    /// <summary>Gets or sets the local path or https url.</summary>
    public string Location
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Pending(null);
            ClearEntries();
        }
    } = string.Empty;

    /// <summary>Gets or sets the pinned git revision.</summary>
    public string Commit
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Pending(null);
            }
        }
    } = string.Empty;

    /// <summary>Gets or sets the chosen catalog identifier.</summary>
    public string? Entry
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Pending(null);
            Raise(nameof(CatalogSource));
        }
    }

    /// <summary>Gets the destination of a catalog review before any network request.</summary>
    public string CatalogSource => Entry is { } id && _catalog.TryGetValue(id, out var item)
        ? $"{item.Url}\n{item.Commit}"
        : "Choose a trusted catalog entry to inspect the repository before connecting.";

    /// <summary>Gets or sets the active plugin identifier.</summary>
    public string? Selected
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            CancelReview();
            Raise(nameof(Details));
            Raise(nameof(CanRevoke));
            Raise(nameof(CanRollback));
        }
    }

    /// <summary>Gets whether a folder is supported.</summary>
    public bool IsLocal => Mode == 0;

    /// <summary>Gets whether a commit is required.</summary>
    public bool IsGit => Mode == 1;

    /// <summary>Gets whether to display the catalog picker.</summary>
    public bool IsCatalog => Mode == CatalogMode;

    /// <summary>Gets available team packages.</summary>
    public string[] Entries { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets the installed plugin identifiers.</summary>
    public string[] Installed { get; private set => Set(ref field, value); }

    /// <summary>Gets the current installed package summary.</summary>
    public string Details => Current?.Description ?? "Select a plugin to inspect its permissions.";

    /// <summary>Gets whether a selected installation can be removed.</summary>
    public bool CanRevoke => Current is not null;

    /// <summary>Gets whether an older snapshot is available.</summary>
    public bool CanRollback
    {
        get
        {
            try
            {
                return Current is { } current && _store.Rollback(current.Manifest.Id) is not null;
            }
            catch (Exception error) when (PluginStore.IsFailure(error))
            {
                return false;
            }
        }
    }

    /// <summary>Gets the exact contributions awaiting approval.</summary>
    public string Review => _pending?.Description ?? string.Empty;

    /// <summary>Gets whether an explicit activation is available.</summary>
    public bool CanActivate => _pending is not null;

    /// <summary>Gets the latest outcome.</summary>
    public string Status { get; private set => Set(ref field, value); } = "Review a plugin before granting its permissions.";

    /// <summary>Gets whether a remote or local read is pending.</summary>
    public bool Busy { get; private set => Set(ref field, value); }

    /// <summary>Gets the installed package for the current selection.</summary>
    private PluginPackage? Current => Selected is { } id ? _active.GetValueOrDefault(id) : null;

    /// <inheritdoc/>
    public void Dispose()
    {
        _closed = true;
        _ending.Cancel();
        _ending.Dispose();
    }

    /// <summary>Discards a review without changing the installed revisions or source fields.</summary>
    internal void CancelReview()
    {
        if (!CanActivate)
        {
            return;
        }

        Pending(null);
        Status = "Review cancelled. No permissions changed.";
    }

    /// <summary>Clears the previous catalog on a source change.</summary>
    private void ClearEntries()
    {
        _catalog.Clear();
        Entries = [];
        Entry = null;
    }

    /// <summary>Updates the permission prompt.</summary>
    /// <param name="package">A newly inspected snapshot or no approval.</param>
    private void Pending(PluginPackage? package)
    {
        _pending = package;
        Raise(nameof(Review));
        Raise(nameof(CanActivate));
    }
}
