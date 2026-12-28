// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using Avalonia.Threading;

namespace AgentGrid.App.ViewModels;

/// <summary>Separates untrusted web submissions from owner-authorized delivery.</summary>
internal sealed partial class GuestReviewViewModel
{
    /// <summary>Discards the selected reply without sending it anywhere.</summary>
    internal void Reject()
    {
        if (!CanModerate || Selected is not { } reply)
        {
            return;
        }

        Remove(reply);
        Status = "Reply discarded. Nothing was sent.";
    }

    /// <summary>Queues exactly the submission inspected by the owner.</summary>
    /// <returns>Completion of the delivery attempt.</returns>
    internal async Task AcceptAsync()
    {
        if (!CanModerate || !Current() || _thread is null || _lifetime is null || Selected is not { } reply)
        {
            Refresh();
            return;
        }

        var token = _lifetime.Token;
        Busy = true;
        Raise(nameof(CanModerate));
        try
        {
            var accepted = await deliver(_thread, reply, token);
            if (token.IsCancellationRequested)
            {
                return;
            }

            if (accepted)
            {
                Remove(reply);
            }

            Status = accepted ? "Accepted and queued in the reviewed conversation." : "Delivery unavailable. Check the node and retry.";
        }
        catch (Exception error) when (DeliveryFailure(error))
        {
            if (!token.IsCancellationRequested)
            {
                Status = "Could not queue this reply. Check the connection and retry.";
            }
        }
        finally
        {
            Busy = false;
            Raise(nameof(CanModerate));
        }
    }

    /// <summary>Identifies a recoverable failure during delivery.</summary>
    /// <param name="error">Upload or dispatch failure.</param>
    /// <returns>Whether the owner may retry.</returns>
    private static bool DeliveryFailure(Exception error) =>
        error is IOException or OperationCanceledException or InvalidOperationException or UnauthorizedAccessException or TimeoutException or System.Net.Sockets.SocketException;

    /// <summary>Removes a decided submission.</summary>
    /// <param name="reply">Reviewed item.</param>
    private void Remove(GuestReply reply)
    {
        _ = Pending.Remove(reply);
        Selected = Pending.Count == 0 ? null : Pending[0];
    }

    /// <summary>Returns only the encoded preview and a single-use moderation ticket.</summary>
    /// <returns>HTML for the isolated guest page.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private async Task<string> ReadAsync() => await Dispatcher.UIThread.InvokeAsync(() =>
    {
        if (!Current() || _server is not { } server)
        {
            return string.Empty;
        }

        var ticket = server.Grant.Issue(Preview);
        return $"""
            <h2>Shared conversation</h2><pre>{WebUtility.HtmlEncode(Preview)}</pre>
            <form><input type="hidden" name="ticket" value="{ticket}">
            <h2>Reply for review</h2>
            <label>Message<textarea name="message" maxlength="4000" rows="5"></textarea></label>
            <label>Optional file (up to 256 KiB)<input type="file" name="attachment"></label>
            <button type="submit">Send for review</button></form>
            """;
    });

    /// <summary>Checks the exact isolated form and adds only an untrusted moderation item.</summary>
    /// <param name="secret">Presented invitation.</param>
    /// <param name="fields">Decoded form.</param>
    /// <returns>Whether the submission is awaiting a decision.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private async Task<bool> SubmitAsync(string secret, Dictionary<string, string> fields) => await Dispatcher.UIThread.InvokeAsync(() =>
    {
        if (!Current() || _server is null || Pending.Count >= QueueLimit || !fields.TryGetValue("ticket", out var ticket)
            || !_server.Grant.Consume(secret, ticket, Preview) || !GuestReply.TryCreate(fields, out var reply))
        {
            return false;
        }

        Pending.Add(reply);
        Selected ??= reply;
        Status = $"{Pending.Count} awaiting review. No guest submission is sent automatically.";
        return true;
    });
}
