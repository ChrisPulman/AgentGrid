// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text.Json;

namespace AgentGrid.Engine.Runs;

/// <summary>Delivers redacted lifecycle events to an owner-enabled local journal without executing code.</summary>
internal sealed class LifecycleHooks
{
    /// <summary>The successful append outcome.</summary>
    private const string Delivered = "delivered";

    /// <summary>The largest recipient name.</summary>
    private const int MaxRecipientLength = 64;

    /// <summary>The maximum append timeout in seconds.</summary>
    private const int MaxTimeoutSeconds = 30;

    /// <summary>The number of recent delivery outcomes retained.</summary>
    private const int MaxAudit = 100;

    /// <summary>Protects delivery ordering and audit snapshots.</summary>
    private readonly Lock _gate = new();

    /// <summary>The event keys already appended to the journal.</summary>
    private readonly HashSet<string> _delivered = [with(StringComparer.Ordinal)];

    /// <summary>The bounded delivery outcomes.</summary>
    private readonly List<string> _audit = [];

    /// <summary>The fixed local recipient file.</summary>
    private readonly string _journal;

    /// <summary>The owner-readable delivery audit.</summary>
    private readonly string _auditPath;

    /// <summary>The maximum append duration.</summary>
    private readonly TimeSpan _timeout;

    /// <summary>The tail of the ordered delivery queue.</summary>
    private Task _pending = Task.CompletedTask;

    /// <summary>Initializes a new instance of the <see cref="LifecycleHooks"/> class.</summary>
    /// <param name="folder">The private host folder, never a project folder.</param>
    /// <param name="timeout">The journal delivery timeout.</param>
    /// <param name="recipient">The owner-selected outbox name.</param>
    /// <exception cref="ArgumentException">The recipient is invalid.</exception>
    internal LifecycleHooks(string folder, TimeSpan timeout, string recipient = "events")
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(timeout, TimeSpan.FromMilliseconds(1));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(timeout, TimeSpan.FromSeconds(MaxTimeoutSeconds));
        _timeout = timeout;
        if (!IsRecipient(recipient))
        {
            throw new ArgumentException("Invalid recipient name.", nameof(recipient));
        }

        _journal = Path.Combine(folder, $"lifecycle-{recipient}.log");
        _auditPath = Path.Combine(folder, $"lifecycle-{recipient}.audit.log");
        if (File.Exists(_journal))
        {
            foreach (var line in File.ReadLines(_journal))
            {
                if (line.StartsWith("v1|", StringComparison.Ordinal))
                {
                    _ = _delivered.Add(line);
                }
            }
        }
    }

    /// <summary>Gets the last hundred delivery outcomes without exception messages or task content.</summary>
    internal string[] Audit
    {
        get
        {
            lock (_gate)
            {
                return [.. _audit];
            }
        }
    }

    /// <summary>Reads opt-in configuration only from the private host folder.</summary>
    /// <param name="folder">The host folder.</param>
    /// <returns>The trusted journal handler, or no handler when disabled or invalid.</returns>
    internal static LifecycleHooks? Load(string folder)
    {
        try
        {
            var path = Path.Combine(folder, "lifecycle-hooks.json");
            if (!File.Exists(path))
            {
                return null;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.GetProperty("handler").GetString() != "journal" || !root.GetProperty("enabled").GetBoolean())
            {
                return null;
            }

            var recipient = root.TryGetProperty("recipient", out var name) ? name.GetString() ?? string.Empty : "events";
            return new(folder, TimeSpan.FromMilliseconds(root.GetProperty("timeoutMilliseconds").GetInt32()), recipient);
        }
        catch (Exception exception) when (IsConfigurationFailure(exception))
        {
            return null;
        }
    }

    /// <summary>Queues an immutable allowlisted event and deduplicates repeated delivery.</summary>
    /// <param name="taskId">The opaque task identifier.</param>
    /// <param name="kind">An allowlisted lifecycle kind.</param>
    /// <param name="lane">The lane.</param>
    /// <param name="occurrence">The stable occurrence, such as the approval identifier.</param>
    /// <exception cref="ArgumentException">The event kind is unknown.</exception>
    internal void Publish(Guid taskId, string kind, int lane = 0, int occurrence = 0)
    {
        if (kind is not ("start" or "approval" or "completion" or "failure"))
        {
            throw new ArgumentException("Unknown lifecycle event.", nameof(kind));
        }

        var entry = string.Create(CultureInfo.InvariantCulture, $"v1|{taskId:D}|{kind}|{lane}|{occurrence}");
        lock (_gate)
        {
            _pending = DeliverAsync(_pending, entry);
        }
    }

    /// <summary>Waits for queued deliveries.</summary>
    /// <returns>The queued delivery work.</returns>
    internal async Task DrainAsync()
    {
        Task pending;
        lock (_gate)
        {
            pending = _pending;
        }

        await pending.ConfigureAwait(false);
    }

    /// <summary>Recognizes configuration failures without disclosing their content.</summary>
    /// <param name="exception">The read failure.</param>
    /// <returns>Whether the configuration should remain disabled.</returns>
    private static bool IsConfigurationFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
        or KeyNotFoundException or ArgumentException or FormatException;

    /// <summary>Validates a recipient as a simple local file name.</summary>
    /// <param name="recipient">The owner-selected name.</param>
    /// <returns>Whether the name is supported on every platform.</returns>
    private static bool IsRecipient(string recipient)
    {
        if (recipient.Length is < 1 or > MaxRecipientLength)
        {
            return false;
        }

        foreach (var value in recipient)
        {
            if (!char.IsAsciiLetterOrDigit(value) && value != '-')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Attempts an append after earlier events and records a redacted outcome.</summary>
    /// <param name="previous">Earlier delivery work.</param>
    /// <param name="entry">The allowlisted event key.</param>
    /// <returns>The delivery work.</returns>
    private async Task DeliverAsync(Task previous, string entry)
    {
        await Task.Yield();
        await previous.ConfigureAwait(false);
        if (_delivered.Contains(entry))
        {
            return;
        }

        var outcome = await AppendAsync(_journal, entry).ConfigureAwait(false);
        if (outcome == Delivered)
        {
            _ = _delivered.Add(entry);
        }

        var auditOutcome = await AppendAsync(_auditPath, $"{entry}|{outcome}").ConfigureAwait(false);
        if (auditOutcome != Delivered)
        {
            outcome = $"{outcome}|audit-{auditOutcome}";
        }

        lock (_gate)
        {
            _audit.Add($"{entry}|{outcome}");
            if (_audit.Count > MaxAudit)
            {
                _audit.RemoveAt(0);
            }
        }
    }

    /// <summary>Appends a redacted line with a bounded cancellation deadline.</summary>
    /// <param name="path">The owner-controlled destination.</param>
    /// <param name="entry">The redacted record.</param>
    /// <returns>The delivery outcome without exception messages.</returns>
    private async Task<string> AppendAsync(string path, string entry)
    {
        using var timeout = new CancellationTokenSource(_timeout);
        try
        {
            await File.AppendAllTextAsync(path, $"{entry}\n", timeout.Token).ConfigureAwait(false);
            return Delivered;
        }
        catch (OperationCanceledException)
        {
            return "timeout";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "failed";
        }
    }
}
