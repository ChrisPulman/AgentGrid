// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Drivers;

/// <summary>Remembers which accounts of agents have no usage left. Its user guards it against use from two threads.</summary>
/// <param name="store">The node's folder.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class AgentAccounts(NodeStore store, TimeProvider timeProvider)
{
    /// <summary>How long to leave an account alone when it did not say when it has usage left again.</summary>
    private static readonly TimeSpan UnknownReset = TimeSpan.FromMinutes(15);

    /// <summary>How long to leave an account without credits alone. A daily or monthly spend limit goes away without the user.</summary>
    private static readonly TimeSpan CreditCheck = TimeSpan.FromDays(1);

    /// <summary>How long an agent can still say that an account is used up after its user has topped it up.</summary>
    private static readonly TimeSpan Delay = TimeSpan.FromMinutes(6);

    /// <summary>The accounts that are used up, and until when.</summary>
    private readonly Dictionary<string, AccountLimit> _limited = store.LoadAccounts();

    /// <summary>The accounts whose users say that they have usage again, and until when to believe that.</summary>
    private readonly Dictionary<string, DateTimeOffset> _believed = [];

    /// <summary>Gets what is known about an account.</summary>
    /// <param name="id">The agent.</param>
    /// <returns>The limit, or the default value when there is none.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal AccountLimit Get(string id) => _limited.GetValueOrDefault(id);

    /// <summary>Notes that a run ended because the account has no usage left.</summary>
    /// <param name="id">The agent.</param>
    /// <param name="state">Why.</param>
    /// <param name="resetsAt">When it has usage again, in Unix seconds, or zero when that is not known.</param>
    internal void Set(string id, AccountState state, long resetsAt)
    {
        _ = _believed.Remove(id);
        _limited[id] = Create(state, resetsAt);
        Save();
    }

    /// <summary>Forgets that an account was used up, because its user topped it up.</summary>
    /// <param name="id">The agent.</param>
    /// <returns>Whether it was used up.</returns>
    internal bool Forget(string id)
    {
        if (!_limited.Remove(id))
        {
            return false;
        }

        _believed[id] = timeProvider.GetUtcNow() + Delay;
        Save();
        return true;
    }

    /// <summary>Forgets the limits whose time is over.</summary>
    /// <returns>Whether there was one.</returns>
    internal bool Release()
    {
        var now = timeProvider.GetUtcNow();
        var hasChanged = false;
        foreach (var (id, limit) in _limited)
        {
            hasChanged |= limit.Until <= now && _limited.Remove(id);
        }

        if (hasChanged)
        {
            Save();
        }

        return hasChanged;
    }

    /// <summary>Remembers what an agent says about its account. Most agents say nothing before they work.</summary>
    /// <param name="id">The agent.</param>
    /// <param name="kind">The product.</param>
    /// <param name="report">What it says.</param>
    /// <returns>Whether that is news.</returns>
    internal bool Note(string id, AgentKind kind, AccountReport report)
    {
        var known = Get(id);
        if (report.State == AccountState.Ready)
        {
            // Copilot does not tell its hourly and weekly limits. Only a run finds them.
            if ((kind == AgentKind.Copilot && known.State == AccountState.UsedUpForNow) || !_limited.Remove(id))
            {
                return false;
            }
        }
        else if (!report.IsEmpty || _believed.GetValueOrDefault(id) > timeProvider.GetUtcNow())
        {
            return false;
        }
        else
        {
            var limit = Create(report.State, report.ResetsAt);
            if (limit == known)
            {
                return false;
            }

            _limited[id] = limit;
        }

        Save();
        return true;
    }

    /// <summary>Works out how long to leave an account alone.</summary>
    /// <param name="state">Why it has no usage left.</param>
    /// <param name="resetsAt">When it has usage again, in Unix seconds, or zero when that is not known.</param>
    /// <returns>The limit.</returns>
    private AccountLimit Create(AccountState state, long resetsAt)
    {
        var now = timeProvider.GetUtcNow();
        if (state == AccountState.NoCredits)
        {
            return new(state, now + CreditCheck);
        }

        return resetsAt > now.ToUnixTimeSeconds()
            ? new(AccountState.UsedUp, DateTimeOffset.FromUnixTimeSeconds(resetsAt))
            : new(AccountState.UsedUpForNow, now + UnknownReset);
    }

    /// <summary>Saves the accounts that are used up. The node goes on without the file when that fails.</summary>
    private void Save()
    {
        try
        {
            store.SaveAccounts(_limited);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }
}
