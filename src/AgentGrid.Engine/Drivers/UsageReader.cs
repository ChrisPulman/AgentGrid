// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Reads how much of the limits of an account is used, as the agents report it.</summary>
internal static class UsageReader
{
    /// <summary>The name of a limit for a week.</summary>
    private const string Weekly = "Weekly";

    /// <summary>The name of the limit of Claude for some hours.</summary>
    private const string Session = "5 hours";

    /// <summary>What a limit for all models is called.</summary>
    private const string AllModels = "all models";

    /// <summary>The minutes of an hour.</summary>
    private const long Hour = 60;

    /// <summary>The minutes of a day.</summary>
    private const long Day = 24 * Hour;

    /// <summary>The minutes of a week.</summary>
    private const long Week = 7 * Day;

    /// <summary>Reads the limits of a Claude account.</summary>
    /// <param name="limits">The limits.</param>
    /// <returns>The limits, or null when Claude does not say them.</returns>
    internal static UsageWindow[]? ReadClaude(JsonCursor limits)
    {
        if (!limits.Exists)
        {
            return null;
        }

        var windows = new List<UsageWindow>();
        var list = limits["limits"u8];
        while (list.MoveNext(out var limit))
        {
            if (!limit["percent"u8].Exists)
            {
                continue;
            }

            var name = NameClaude(limit, out var isForAll);
            windows.Add(new(name, Round(limit["percent"u8].GetDouble()), ReadTime(limit["resets_at"u8]), isForAll));
        }

        if (windows.Count == 0)
        {
            // Older versions have no list.
            AddClaude(windows, Session, limits["five_hour"u8]);
            AddClaude(windows, $"{Weekly} · {AllModels}", limits["seven_day"u8]);
        }

        return [.. windows];
    }

    /// <summary>Reads the limits of a Codex account.</summary>
    /// <param name="limits">The limits.</param>
    /// <returns>The limits, or null when Codex does not say them.</returns>
    internal static UsageWindow[]? ReadCodex(JsonCursor limits)
    {
        if (!limits.Exists)
        {
            return null;
        }

        var windows = new List<UsageWindow>();
        AddCodex(windows, limits["primary"u8]);
        AddCodex(windows, limits["secondary"u8]);
        return [.. windows];
    }

    /// <summary>Makes a percentage a whole number from 0 to 100.</summary>
    /// <param name="percent">The percentage.</param>
    /// <returns>The number.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Round(double percent) => (int)Math.Clamp(Math.Round(percent, MidpointRounding.AwayFromZero), 0, UsageWindow.Full);

    /// <summary>Reads a time that is written as text.</summary>
    /// <param name="time">The time.</param>
    /// <returns>The time in Unix seconds, or zero when there is none.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static long ReadTime(JsonCursor time) =>
        DateTimeOffset.TryParse(time.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var value) ? value.ToUnixTimeSeconds() : 0;

    /// <summary>Names a limit of Claude.</summary>
    /// <param name="limit">The limit.</param>
    /// <param name="isForAll">Whether it is for all work.</param>
    /// <returns>The name.</returns>
    private static string NameClaude(JsonCursor limit, out bool isForAll)
    {
        var scope = limit["scope"u8];
        isForAll = !scope.Exists;
        if (limit["group"u8].Is("session"u8))
        {
            return Session;
        }

        var period = limit["group"u8].Is("weekly"u8) ? Weekly : "Limit";
        if (isForAll)
        {
            return $"{period} · {AllModels}";
        }

        var model = scope["model"u8]["display_name"u8].GetString();
        return $"{period} · {(model.Length > 0 ? model : "some work")}";
    }

    /// <summary>Adds a limit of an older Claude.</summary>
    /// <param name="windows">The limits.</param>
    /// <param name="name">Its name.</param>
    /// <param name="limit">The limit.</param>
    private static void AddClaude(List<UsageWindow> windows, string name, JsonCursor limit)
    {
        if (limit["utilization"u8].Exists)
        {
            windows.Add(new(name, Round(limit["utilization"u8].GetDouble()), ReadTime(limit["resets_at"u8]), IsForAll: true));
        }
    }

    /// <summary>Adds a limit of Codex.</summary>
    /// <param name="windows">The limits.</param>
    /// <param name="limit">The limit.</param>
    private static void AddCodex(List<UsageWindow> windows, JsonCursor limit)
    {
        if (limit["usedPercent"u8].Exists)
        {
            windows.Add(new(NamePeriod(limit["windowDurationMins"u8].GetInt64()), Round(limit["usedPercent"u8].GetDouble()), limit["resetsAt"u8].GetInt64(), IsForAll: true));
        }
    }

    /// <summary>Names a period.</summary>
    /// <param name="minutes">Its length in minutes.</param>
    /// <returns>The name.</returns>
    private static string NamePeriod(long minutes) => minutes switch
    {
        <= 0 => "Plan",
        Week => Weekly,
        Day => "Daily",
        > Day => $"{minutes / Day} days",
        >= Hour => $"{minutes / Hour} hours",
        _ => $"{minutes} minutes",
    };
}
