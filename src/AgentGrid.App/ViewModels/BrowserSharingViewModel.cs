// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using Avalonia.Threading;

namespace AgentGrid.App.ViewModels;

/// <summary>Requires desktop consent for one task and keeps grants out of saved settings.</summary>
/// <param name="selected">The currently selected task.</param>
/// <param name="read">Reads the scoped task.</param>
/// <param name="revision">Reads its current revision.</param>
/// <param name="act">Applies a permitted command.</param>
internal sealed class BrowserSharingViewModel(
    Func<ThreadViewModel?> selected,
    Func<ThreadViewModel, bool, bool, bool, Task<string>> read,
    Func<ThreadViewModel, string> revision,
    Func<ThreadViewModel, Dictionary<string, string>, Task<bool>> act) : ViewModel, IAsyncDisposable
{
    /// <summary>The default IPv4 loopback port and local target for private HTTPS tunnels.</summary>
    internal const int Port = 8788;

    /// <summary>The explicitly enabled listener.</summary>
    private BrowserCompanion? _companion;

    /// <summary>The consented conversation.</summary>
    private ThreadViewModel? _thread;

    /// <summary>The consented run within that conversation.</summary>
    private Guid _taskId;

    /// <summary>The captured steering grant.</summary>
    private bool _steering;

    /// <summary>The captured stopping grant.</summary>
    private bool _stopping;

    /// <summary>The captured answering grant.</summary>
    private bool _answering;

    /// <summary>The run the user reviewed before enabling access.</summary>
    private Guid _reviewedTask;

    /// <summary>Gets the independent guest moderation session.</summary>
    public GuestReviewViewModel Guests { get; init; } = new(static () => null, static _ => false, static (_, _, _) => Task.FromResult(false));

    /// <summary>Gets or sets the exact browser origin of a user-provisioned private HTTPS tunnel.</summary>
    public string Origin { get; set => Set(ref field, value); } = "http://127.0.0.1:8788";

    /// <summary>Gets the current selection for the sharing form.</summary>
    public ThreadViewModel? SelectedTask => selected();

    /// <summary>Gets or sets explicit consent to share task and project diff contents.</summary>
    public bool Consents
    {
        get;
        set
        {
            _reviewedTask = value ? SelectedTask?.TaskId ?? Guid.Empty : Guid.Empty;
            _ = Set(ref field, value);
        }
    }

    /// <summary>Gets or sets whether steering may be granted.</summary>
    public bool AllowsSteering { get; set => Set(ref field, value); }

    /// <summary>Gets or sets whether stopping may be granted.</summary>
    public bool AllowsStopping { get; set => Set(ref field, value); }

    /// <summary>Gets or sets whether answers may be granted.</summary>
    public bool AllowsAnswering { get; set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether a listener is running.</summary>
    public bool IsEnabled { get; private set => Set(ref field, value); }

    /// <summary>Gets the secret for deliberate transfer to the browser.</summary>
    public string Secret { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets whether to reveal the current grant on screen.</summary>
    public bool RevealSecret { get; set => Set(ref field, value); }

    /// <summary>Gets the session status.</summary>
    public string Status { get; private set => Set(ref field, value); } = "Browser access is off.";

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await Guests.DisposeAsync();
        await RevokeAsync().ConfigureAwait(false);
    }

    /// <summary>Discards pending permissions on selection changes without retargeting an active grant.</summary>
    internal void SelectionChanged()
    {
        if (!IsEnabled)
        {
            ResetPermissions();
            Status = "Browser access is off.";
        }

        Raise(nameof(SelectedTask));
    }

    /// <summary>Starts only after explicit consent for the selected task.</summary>
    internal void Enable()
    {
        if (IsEnabled)
        {
            return;
        }

        if (SelectedTask is not { IsActive: true } thread || thread.TaskId != _reviewedTask || !Consents)
        {
            ResetPermissions();
            Status = "Select an active task and consent to sharing its contents first.";
            return;
        }

        try
        {
            _thread = thread;
            _taskId = thread.TaskId;
            (_steering, _stopping, _answering) = (AllowsSteering, AllowsStopping, AllowsAnswering);
            var port = Uri.TryCreate(Origin, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp ? uri.Port : Port;
            _companion = new(port, Origin, ReadAsync, ActAsync);
            Secret = _companion.Grant.Secret;
            IsEnabled = true;
            Status = $"Sharing {thread.Title} for 30 minutes. Open {Origin} and enter the secret. Revoke before changing scope.";
        }
        catch (Exception exception) when (exception is HttpListenerException or ArgumentException or PlatformNotSupportedException)
        {
            Status = $"Browser access could not start. {exception.Message}";
        }
    }

    /// <summary>Revokes access before waiting for the listener to close.</summary>
    /// <returns>The closing operation.</returns>
    internal async Task RevokeAsync()
    {
        var companion = _companion;
        companion?.Grant.Revoke();
        _companion = null;
        RevealSecret = false;
        Secret = string.Empty;
        _thread = null;
        ResetPermissions();
        IsEnabled = false;
        Status = "Browser access revoked.";
        if (companion is not null)
        {
            await companion.DisposeAsync();
        }
    }

    /// <summary>Clears all permissions before another run can be shared.</summary>
    private void ResetPermissions()
    {
        Consents = false;
        AllowsSteering = false;
        AllowsStopping = false;
        AllowsAnswering = false;
    }

    /// <summary>Reads the snapshot and issues its one-use ticket on the desktop thread.</summary>
    /// <returns>The escaped markup.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task<string> ReadAsync() => Dispatcher.UIThread.InvokeAsync(async () =>
    {
        if (_companion is not { } companion || _thread is not { } thread || thread.TaskId != _taskId)
        {
            return "<p>This shared task has ended. Ask for a new desktop grant.</p>";
        }

        var displayedRevision = revision(thread);
        var markup = await read(thread, _steering, _stopping, _answering);
        var ticket = companion.Grant.Issue(displayedRevision);
        return markup.Replace("<form>", $"<form><input type=\"hidden\" name=\"ticket\" value=\"{ticket}\">", StringComparison.Ordinal);
    });

    /// <summary>Consumes a fresh ticket and applies only a captured permission on the desktop thread.</summary>
    /// <param name="secret">The presented credential.</param>
    /// <param name="fields">The bounded form fields.</param>
    /// <returns>Whether the command was accepted.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task<bool> ActAsync(string secret, Dictionary<string, string> fields) => Dispatcher.UIThread.InvokeAsync(async () =>
    {
        if (_companion is not { } companion || _thread is not { IsActive: true } thread || thread.TaskId != _taskId
            || !fields.TryGetValue("ticket", out var ticket) || !companion.Grant.Consume(secret, ticket, revision(thread))
            || !fields.TryGetValue("action", out var action) || !Allows(action))
        {
            return false;
        }

        return await act(thread, fields);
    });

    /// <summary>Checks the immutable session scope.</summary>
    /// <param name="action">The requested command.</param>
    /// <returns>Whether it was explicitly granted.</returns>
    private bool Allows(string action) => action switch
    {
        "steer" => _steering,
        "stop" => _stopping,
        "allow" or "deny" => _answering,
        _ => false,
    };
}
