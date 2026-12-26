// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Says how often a scheduled task runs.</summary>
internal enum ScheduleRepeat
{
    /// <summary>One time.</summary>
    Once = 0,

    /// <summary>Every hour.</summary>
    Hourly = 1,

    /// <summary>Every day.</summary>
    Daily = 2,

    /// <summary>From Monday to Friday.</summary>
    Weekdays = 3,

    /// <summary>Every week on the same day.</summary>
    Weekly = 4,
}
