// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Edits the optional weekly window using the Master's time zone.</summary>
internal sealed partial class NodeViewModel
{
    /// <summary>All seven weekdays.</summary>
    private const int EveryDay = 127;

    /// <summary>The saved weekly window.</summary>
    private NodeAvailability? _availability;

    /// <summary>Gets or sets whether the grid observes weekly availability.</summary>
    public bool HasAvailability
    {
        get => _availability is not null;
        set
        {
            if (value == HasAvailability)
            {
                return;
            }

            _availability = value ? new(EveryDay, 0, 0, TimeZoneInfo.Local.Id) { ZoneRules = TimeZoneInfo.Local.ToSerializedString() } : null;
            SaveAvailability();
        }
    }

    /// <summary>Gets the time zone used by this weekly window.</summary>
    public string AvailabilityZone => $"Time zone: {_availability?.TimeZoneId ?? TimeZoneInfo.Local.Id} (Master)";

    /// <summary>Gets the full window and its current state.</summary>
    public string AvailabilityDescription => _availability?.Describe(TimeProvider.System.GetUtcNow()) ?? "Available at any time";

    /// <summary>Gets the compact Grid indicator.</summary>
    public string AvailabilityLabel => _availability?.AvailableUntil(TimeProvider.System.GetUtcNow()) is null ? "Outside hours" : "Available now";

    /// <summary>Gets or sets the start of each chosen day.</summary>
    public TimeSpan? AvailabilityFrom
    {
        get => TimeSpan.FromMinutes(_availability?.FromMinute ?? 0);
        set
        {
            if (_availability is null || value is not { } time || time == AvailabilityFrom)
            {
                return;
            }

            _availability = _availability with { FromMinute = (int)time.TotalMinutes };
            SaveAvailability();
        }
    }

    /// <summary>Gets or sets the end of each chosen day.</summary>
    public TimeSpan? AvailabilityTo
    {
        get => TimeSpan.FromMinutes(_availability?.ToMinute ?? 0);
        set
        {
            if (_availability is null || value is not { } time || time == AvailabilityTo)
            {
                return;
            }

            _availability = _availability with { ToMinute = (int)time.TotalMinutes };
            SaveAvailability();
        }
    }

    /// <summary>Gets or sets whether Sunday is selected.</summary>
    public bool AvailabilitySunday { get => HasDay(DayOfWeek.Sunday); set => SetAvailabilityDay(DayOfWeek.Sunday, value); }

    /// <summary>Gets or sets whether Monday is selected.</summary>
    public bool AvailabilityMonday { get => HasDay(DayOfWeek.Monday); set => SetAvailabilityDay(DayOfWeek.Monday, value); }

    /// <summary>Gets or sets whether Tuesday is selected.</summary>
    public bool AvailabilityTuesday { get => HasDay(DayOfWeek.Tuesday); set => SetAvailabilityDay(DayOfWeek.Tuesday, value); }

    /// <summary>Gets or sets whether Wednesday is selected.</summary>
    public bool AvailabilityWednesday { get => HasDay(DayOfWeek.Wednesday); set => SetAvailabilityDay(DayOfWeek.Wednesday, value); }

    /// <summary>Gets or sets whether Thursday is selected.</summary>
    public bool AvailabilityThursday { get => HasDay(DayOfWeek.Thursday); set => SetAvailabilityDay(DayOfWeek.Thursday, value); }

    /// <summary>Gets or sets whether Friday is selected.</summary>
    public bool AvailabilityFriday { get => HasDay(DayOfWeek.Friday); set => SetAvailabilityDay(DayOfWeek.Friday, value); }

    /// <summary>Gets or sets whether Saturday is selected.</summary>
    public bool AvailabilitySaturday { get => HasDay(DayOfWeek.Saturday); set => SetAvailabilityDay(DayOfWeek.Saturday, value); }

    /// <summary>Gets whether this agent has a schedule that currently prevents new work.</summary>
    internal bool IsOutsideHours => _availability is not null && _availability.AvailableUntil(TimeProvider.System.GetUtcNow()) is null;

    /// <summary>Checks a weekday in the current window.</summary>
    /// <param name="day">The weekday.</param>
    /// <returns>Whether selected.</returns>
    private bool HasDay(DayOfWeek day) => ((_availability?.Days ?? 0) & (1 << (int)day)) != 0;

    /// <summary>Saves a changed window and refreshes its description.</summary>
    private void SaveAvailability()
    {
        Raise(nameof(AvailabilitySunday));
        Raise(nameof(AvailabilityMonday));
        Raise(nameof(AvailabilityTuesday));
        Raise(nameof(AvailabilityWednesday));
        Raise(nameof(AvailabilityThursday));
        Raise(nameof(AvailabilityFriday));
        Raise(nameof(AvailabilitySaturday));
        Raise(nameof(HasAvailability));
        Raise(nameof(AvailabilityZone));
        Raise(nameof(AvailabilityFrom));
        Raise(nameof(AvailabilityTo));
        RefreshAvailability();
        if (_isLoading)
        {
            return;
        }

        ShowState(_isOnline);
        _onChanged();
    }

    /// <summary>Refreshes the time-sensitive availability indicator.</summary>
    private void RefreshAvailability()
    {
        Raise(nameof(AvailabilityDescription));
        Raise(nameof(AvailabilityLabel));
    }

    /// <summary>Changes one day in the weekly window.</summary>
    /// <param name="weekday">The day to update.</param>
    /// <param name="enabled">Whether it is selected.</param>
    private void SetAvailabilityDay(DayOfWeek weekday, bool enabled)
    {
        var day = 1 << (int)weekday;
        if (_availability is null || ((_availability.Days & day) != 0) == enabled)
        {
            return;
        }

        if (!enabled && _availability.Days == day)
        {
            Raise(nameof(AvailabilitySunday));
            Raise(nameof(AvailabilityMonday));
            Raise(nameof(AvailabilityTuesday));
            Raise(nameof(AvailabilityWednesday));
            Raise(nameof(AvailabilityThursday));
            Raise(nameof(AvailabilityFriday));
            Raise(nameof(AvailabilitySaturday));
            return;
        }

        _availability = _availability with { Days = enabled ? _availability.Days | day : _availability.Days & ~day };
        SaveAvailability();
    }
}
