// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows how much of its limits the account of an agent has used.</summary>
internal sealed class UsageViewModel : ViewModel
{
    /// <summary>What the tooltip says when nobody knows the usage.</summary>
    internal const string Unknown = "Usage unknown. This agent does not say how much is left, or its computer has not reported it yet.";

    /// <summary>From here on, the ring warns.</summary>
    private const int High = 75;

    /// <summary>From here on, little is left.</summary>
    private const int VeryHigh = 90;

    /// <summary>The days in which the name of the day is enough.</summary>
    private const int NearDays = 6;

    /// <summary>The degrees of one percent.</summary>
    private const double Degrees = 360D / UsageWindow.Full;

    /// <summary>Gets a value indicating whether there is something to show.</summary>
    public bool IsShown { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the usage is known.</summary>
    public bool IsKnown { get; private set => Set(ref field, value); }

    /// <summary>Gets the used part of the limit that ends first, from 0 to 100.</summary>
    public int Percent { get; private set => Set(ref field, value); }

    /// <summary>Gets the length of the ring in degrees.</summary>
    public double Angle { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether much is used.</summary>
    public bool IsHigh { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether little is left.</summary>
    public bool IsVeryHigh { get; private set => Set(ref field, value); }

    /// <summary>Gets every limit with its reset.</summary>
    public string Details { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Shows the usage of an agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="isOnline">Whether its host is connected.</param>
    /// <param name="now">The current time.</param>
    internal void Update(AgentInstallation agent, bool isOnline, DateTimeOffset now)
    {
        // After a reset the old number is wrong. The next report brings the new one.
        var windows = Array.FindAll(agent.Usage, window => window.ResetsAt == 0 || window.ResetsAt > now.ToUnixTimeSeconds());
        var hasGeneral = Array.Exists(windows, static window => window.IsForAll);
        var percent = 0;
        foreach (var window in windows)
        {
            percent = window.IsForAll || !hasGeneral ? Math.Max(percent, window.Percent) : percent;
        }

        IsShown = isOnline && agent.IsUsable;
        IsKnown = windows.Length > 0;
        Percent = percent;
        Angle = percent * Degrees;
        IsHigh = percent is >= High and < VeryHigh;
        IsVeryHigh = percent >= VeryHigh;
        Details = IsKnown ? Describe(windows, now) : Unknown;
    }

    /// <summary>Describes the limits.</summary>
    /// <param name="windows">The limits.</param>
    /// <param name="now">The current time.</param>
    /// <returns>Two lines for each limit.</returns>
    private static string Describe(UsageWindow[] windows, DateTimeOffset now)
    {
        var text = new StringBuilder();
        foreach (var window in windows)
        {
            _ = text.Append(text.Length > 0 ? "\n" : string.Empty)
                .Append(CultureInfo.CurrentCulture, $"{window.Name}: {window.Percent}% used, {UsageWindow.Full - window.Percent}% left");
            if (window.ResetsAt == 0)
            {
                continue;
            }

            var reset = DateTimeOffset.FromUnixTimeSeconds(window.ResetsAt);
            var format = reset - now < TimeSpan.FromDays(NearDays) ? $"ddd {CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern}" : "g";
            _ = text.Append("\nResets ").Append(reset.ToLocalTime().ToString(format, CultureInfo.CurrentCulture));
        }

        return text.ToString();
    }
}
