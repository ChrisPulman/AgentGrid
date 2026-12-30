// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using AgentGrid.App.Services.Browsing;
using AgentGrid.Engine.Browser;

namespace AgentGrid.App.ViewModels;

/// <summary>Coordinates the owner's browser profile, tabs and scoped navigation decisions.</summary>
internal sealed partial class WorkspaceBrowserViewModel : ViewModel, IAsyncDisposable
{
    /// <summary>Name for the initial dedicated browser identity.</summary>
    private const string DefaultName = "Workspace";

    /// <summary>Initial desktop size.</summary>
    private const int DesktopWidth = 1280;

    /// <summary>Initial desktop height.</summary>
    private const int DesktopHeight = 800;

    /// <summary>Single browser profile process at a time.</summary>
    private BrowserSession? _browser;

    /// <summary>Lifetime for all open tabs.</summary>
    private CancellationTokenSource? _stop;

    /// <summary>Active visual pump.</summary>
    private Task _frames = Task.CompletedTask;

    /// <summary>Address awaiting a deliberate HTTPS approval.</summary>
    private Uri? _pending;

    /// <summary>Marks a closed desktop window.</summary>
    private bool _disposed;

    /// <summary>Initializes a new instance of the <see cref="WorkspaceBrowserViewModel"/> class.</summary>
    /// <param name="folder">Master's application data directory.</param>
    /// <param name="userOnly">Whether this profile forbids node access.</param>
    internal WorkspaceBrowserViewModel(string folder, bool userOnly = false)
    {
        UserOnly = userOnly;
        Profiles = new(Path.Combine(folder, "browser-profiles"));
        Executable = BrowserProcess.Discover();
        UseProfile(null, initial: true);
    }

    /// <summary>Gets the tabs belonging to the active browser.</summary>
    public ObservableCollection<BrowserTab> Tabs { get; } = [];

    /// <summary>Gets or sets the page shown by the Master.</summary>
    public BrowserTab? Selected
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            RevokeControl();
            ClearFrame?.Invoke();
            Address = value?.Url ?? string.Empty;
            ClearApproval();
            ConsoleLog = string.Empty;
            NetworkLog = string.Empty;
        }
    }

    /// <summary>Gets or sets the editable destination.</summary>
    public string Address
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                ClearApproval();
            }
        }
    } = string.Empty;

    /// <summary>Gets or sets the owner-selected executable.</summary>
    public string Executable { get; set => Set(ref field, value); }

    /// <summary>Gets the current profile label.</summary>
    public string ProfileName => Profile?.Name ?? DefaultName;

    /// <summary>Gets the approved bookmarks for this profile.</summary>
    public string[] Bookmarks => Profile?.Bookmarks ?? [];

    /// <summary>Gets the current operation result.</summary>
    public string Status { get; private set => Set(ref field, value); } = "Open a local page or review an HTTPS origin.";

    /// <summary>Gets the exact destination awaiting approval.</summary>
    public string PendingOrigin => _pending?.GetLeftPart(UriPartial.Authority) ?? string.Empty;

    /// <summary>Gets whether owner consent is pending.</summary>
    public bool NeedsApproval => _pending is not null;

    /// <summary>Gets whether the private browser is running.</summary>
    public bool Running => _browser is not null;

    /// <summary>Gets whether a navigation command is in progress.</summary>
    public bool Busy { get; private set => Set(ref field, value); }

    /// <summary>Gets or sets the opt-in for user-clicked links within this Master.</summary>
    public bool HandleLinks { get; set => Set(ref field, value); }

    /// <summary>Gets whether this session is reserved exclusively for local user interaction.</summary>
    public bool UserOnly { get; }

    /// <summary>Gets the requested CSS width.</summary>
    public int Width { get; private set => Set(ref field, value); } = DesktopWidth;

    /// <summary>Gets the requested CSS height.</summary>
    public int Height { get; private set => Set(ref field, value); } = DesktopHeight;

    /// <summary>Gets the selected page's developer console.</summary>
    public string ConsoleLog { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the selected page's network trace.</summary>
    public string NetworkLog { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the local viewport subscriber.</summary>
    internal Action<byte[], int, int>? Frame { get; set; }

    /// <summary>Gets or sets the callback for removing stale frames.</summary>
    internal Action? ClearFrame { get; set; }

    /// <summary>Gets the managed profile repository.</summary>
    internal BrowserProfiles Profiles { get; }

    /// <summary>Gets the owner's selected identity.</summary>
    internal BrowserProfile? Profile { get; private set; }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        RevokeControl();
        HandleLinks = false;
        await StopAsync();
    }

    /// <summary>Selects a verified identity while the browser is stopped.</summary>
    /// <param name="profile">Explicit selection, or null to refresh the current identity after dismissal.</param>
    /// <param name="initial">Only a new workspace may automatically select the first saved profile.</param>
    internal void UseProfile(BrowserProfile? profile, bool initial = false)
    {
        if (Running)
        {
            return;
        }

        var known = Profiles.List();
        var selected = profile ?? Profile;
        Profile = initial && known.Length > 0 ? known[0] : Array.Find(known, item => item.Id == selected?.Id);
        Width = Profile?.Width ?? DesktopWidth;
        Height = Profile?.Height ?? DesktopHeight;
        ClearApproval();
        Raise(nameof(ProfileName));
        Raise(nameof(Bookmarks));
    }

    /// <summary>Clears stale consent whenever a destination or scope changes.</summary>
    private void ClearApproval()
    {
        _pending = null;
        Raise(nameof(PendingOrigin));
        Raise(nameof(NeedsApproval));
    }
}
