// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Net;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using Avalonia.Threading;

namespace AgentGrid.App.ViewModels;

/// <summary>Owns an ephemeral guest invitation and a single immutable conversation snapshot.</summary>
/// <param name="selected">Current desktop selection.</param>
/// <param name="retained">Checks that the original thread still exists.</param>
/// <param name="deliver">Desktop-only dispatch after owner approval.</param>
/// <param name="clock">Optional grant clock.</param>
internal sealed partial class GuestReviewViewModel(
    Func<ThreadViewModel?> selected,
    Func<ThreadViewModel, bool> retained,
    Func<ThreadViewModel, GuestReply, CancellationToken, Task<bool>> deliver,
    TimeProvider? clock = null) : ViewModel, IAsyncDisposable
{
    /// <summary>Loopback endpoint behind an optional private tunnel.</summary>
    private const int Port = 8791;

    /// <summary>Bounded memory for pending submissions.</summary>
    private const int QueueLimit = 16;

    /// <summary>Expiry clock shared with the browser grant.</summary>
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>Thread selected during capture.</summary>
    private ThreadViewModel? _thread;

    /// <summary>Dedicated listener with no task controls.</summary>
    private BrowserCompanion? _server;

    /// <summary>Ends outstanding delivery when the grant ends.</summary>
    private CancellationTokenSource? _lifetime;

    /// <summary>Clears expired invitations even when the window is closed.</summary>
    private ITimer? _expiry;

    /// <summary>Shared completion for expiration, manual revocation and disposal.</summary>
    private Task _shutdown = Task.CompletedTask;

    /// <summary>Gets or sets the browser's exact origin.</summary>
    public string Origin { get; set => Set(ref field, value); } = $"http://127.0.0.1:{Port}";

    /// <summary>Gets the exact text offered for sharing.</summary>
    public string Preview { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether a reviewed snapshot exists.</summary>
    public bool HasPreview => Preview.Length > 0;

    /// <summary>Gets or sets consent to share this snapshot.</summary>
    public bool Consents { get; set => Set(ref field, value); }

    /// <summary>Gets whether access is active.</summary>
    public bool IsSharing => _server is not null;

    /// <summary>Gets the invitation, with the credential in the fragment.</summary>
    public string Link { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the owner status.</summary>
    public string Status { get; private set => Set(ref field, value); } = "Select a conversation and preview the history to share.";

    /// <summary>Gets untrusted messages awaiting a desktop decision.</summary>
    public ObservableCollection<GuestReply> Pending { get; } = [];

    /// <summary>Gets or sets the submission under review.</summary>
    public GuestReply? Selected
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(CanModerate));
            }
        }
    }

    /// <summary>Gets whether the selected request is actionable.</summary>
    public bool CanModerate => !Busy && IsSharing && Selected is not null && Pending.Contains(Selected);

    /// <summary>Gets whether an accepted message is being queued.</summary>
    public bool Busy { get; private set => Set(ref field, value); }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync() => await RevokeAsync().ConfigureAwait(false);

    /// <summary>Freezes only explicitly visible turns from the selected thread.</summary>
    internal void Capture()
    {
        if (IsSharing || Busy)
        {
            return;
        }

        Consents = false;
        _thread = selected();
        Preview = string.Empty;
        try
        {
            if (_thread is not null && retained(_thread))
            {
                Preview = _thread.CreateBranchHistory(_thread.TaskId, includeOrigin: false);
            }
        }
        catch (InvalidOperationException)
        {
            _thread = null;
        }

        Raise(nameof(HasPreview));
        Status = HasPreview ? "Review the captured history. Future turns will stay private." : "Select a conversation with available history.";
    }

    /// <summary>Starts a separate loopback guest listener after consent.</summary>
    internal void Share()
    {
        if (!_shutdown.IsCompleted)
        {
            Status = "The previous guest link is closing. Try again in a moment.";
            return;
        }

        if (!ReadyToShare())
        {
            Status = "Preview the selected thread and confirm the snapshot before sharing.";
            return;
        }

        try
        {
            var port = Uri.TryCreate(Origin, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp ? uri.Port : Port;
            _server = new(port, Origin, ReadAsync, SubmitAsync, BrowserSurface.Guest, _clock);
            _lifetime = new();
            _expiry = _clock.CreateTimer(Expire, null, BrowserGrant.Lifetime, Timeout.InfiniteTimeSpan);
            Link = $"{Origin}/#{_server.Grant.Secret}";
            Status = "Link active for 30 minutes. Anyone with the link can read this snapshot and submit replies for review.";
            Raise(nameof(IsSharing));
        }
        catch (Exception error) when (error is HttpListenerException or ArgumentException or PlatformNotSupportedException)
        {
            Status = "Cannot open guest access. Check the private origin and available loopback port.";
        }
    }

    /// <summary>Immediately withdraws the link and clears pending guest data.</summary>
    /// <returns>Completion of the listener shutdown.</returns>
    internal Task RevokeAsync()
    {
        if (_server is null)
        {
            return _shutdown;
        }

        var server = _server;
        server.Grant.Revoke();
        _server = null;
        _expiry?.Dispose();
        _expiry = null;
        _shutdown = CloseListenerAsync(server, _lifetime);
        _lifetime = null;
        Link = string.Empty;
        Preview = string.Empty;
        Consents = false;
        Selected = null;
        Pending.Clear();
        _thread = null;
        Raise(nameof(IsSharing));
        Raise(nameof(HasPreview));
        Status = "Guest access ended. Unaccepted submissions were discarded.";
        return _shutdown;
    }

    /// <summary>Closes an expired or orphaned invitation.</summary>
    internal void Refresh()
    {
        if (_server is not null && !Current())
        {
            _ = RevokeAsync();
        }
    }

    /// <summary>Cancels outstanding submissions and releases the loopback endpoint.</summary>
    /// <param name="server">Listener being withdrawn.</param>
    /// <param name="lifetime">Cancellation for this invitation.</param>
    /// <returns>Completion once the listener has closed.</returns>
    private static async Task CloseListenerAsync(BrowserCompanion server, CancellationTokenSource? lifetime)
    {
        try
        {
            if (lifetime is not null)
            {
                await lifetime.CancelAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            lifetime?.Dispose();
            await server.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Checks consent and the identity of the previewed conversation.</summary>
    /// <returns>Whether a new invitation can be shared.</returns>
    private bool ReadyToShare() => !IsSharing && !Busy && Consents && HasPreview && _thread is not null && retained(_thread) && selected() == _thread;

    /// <summary>Checks that the invitation still identifies the same retained object.</summary>
    /// <returns>Whether the session can still be used.</returns>
    private bool Current() => _server is { } server && server.Grant.Authorizes(server.Grant.Secret) && _thread is not null && retained(_thread);

    /// <summary>Posts expiry work to the UI thread.</summary>
    /// <param name="state">Unused timer state.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Expire(object? state) => Dispatcher.UIThread.Post(Refresh);
}
