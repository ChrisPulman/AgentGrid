// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Trackers;

namespace AgentGrid.App.ViewModels;

/// <summary>Uses a fixed account for the lifetime of each connection.</summary>
internal sealed partial class TrackerBoard
{
    /// <summary>Connects to one destination or refreshes an existing snapshot.</summary>
    /// <returns>The pending read.</returns>
    internal async Task RefreshAsync()
    {
        if (!Ready())
        {
            return;
        }

        if (_account is null)
        {
            if (string.IsNullOrWhiteSpace(Credential) || string.IsNullOrWhiteSpace(Target))
            {
                Status = "Enter a target and credential.";
                return;
            }

            _account = new(Kind, Target.Trim(), Credential.Trim(), Site.Trim(), User.Trim());
            Credential = string.Empty;
            Raise(nameof(Connected));
            Raise(nameof(Scope));
        }

        var account = _account;
        Busy = true;
        Status = "Loading issues…";
        try
        {
            var items = await _tracker.ReadAsync(account, _lifetime.Token);
            if (!ReferenceEquals(account, _account))
            {
                return;
            }

            _items = items;
            Filter();
            Status = $"{items.Length} issues loaded.";
            Select(Array.Find(items, item => item.Id == Selected?.Id));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Failed(error);
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Reports window-local errors to the user.</summary>
    /// <param name="error">Operation failure.</param>
    internal void Failed(Exception error)
    {
        if (error is TrackerLimitException limit)
        {
            _retry = limit.Retry;
        }

        Status = error is InvalidOperationException or IOException or ArgumentException
            ? error.Message
            : "Request interrupted or response unreadable. Refresh before retrying.";
    }

    /// <summary>Requires a fresh approval after any failure or cancellation.</summary>
    /// <param name="account">Original approved scope.</param>
    /// <param name="draft">Exact submitted values.</param>
    /// <returns>The write.</returns>
    private async Task PublishAsync(TrackerAccount account, TrackerDraft draft)
    {
        if (!ReferenceEquals(account, _account) || Current() != draft || !Ready())
        {
            return;
        }

        Busy = true;
        Status = "Submitting reviewed change…";
        try
        {
            Save(_note with { Draft = draft });
            var item = await _tracker.WriteAsync(account, draft, _lifetime.Token);
            if (!ReferenceEquals(account, _account))
            {
                return;
            }

            Save(_note with { Draft = null });
            _items = [item, .. Array.FindAll(_items, existing => existing.Id != item.Id)];
            Filter();
            Select(item);
            Status = $"{item.Key} saved.";
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Failed(error);
            Status += " Check the tracker before resubmitting.";
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Enforces service backoff without automatically replaying operations.</summary>
    /// <returns>Whether the connection is ready.</returns>
    private bool Ready()
    {
        if (Busy || Confirm.IsOpen || _lifetime.IsCancellationRequested)
        {
            return false;
        }

        if (_retry <= _clock.GetUtcNow())
        {
            return true;
        }

        Status = $"Rate limited. Retry after {_retry.ToLocalTime():T}.";
        return false;
    }
}
