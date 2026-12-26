// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Is what a master wants a host to start by itself at set times.</summary>
/// <param name="Tasks">The tasks.</param>
/// <param name="Orchestrators">The nodes that may lead them, in the order of the user.</param>
/// <param name="Workers">The nodes that may get sub-tasks.</param>
/// <param name="Projects">The projects of these tasks.</param>
/// <param name="MasterHostId">The host at which the user sits, or an empty identifier when that is not known.</param>
/// <param name="Zone">The time zone of the user, with its rules, because another system may not know its name.</param>
internal sealed record Agenda(
    ScheduledTask[] Tasks,
    NodeProfile[] Orchestrators,
    NodeProfile[] Workers,
    ProjectInfo[] Projects,
    Guid MasterHostId,
    string Zone)
{
    /// <summary>Reads the time zone.</summary>
    /// <returns>The zone, or the one of this computer when it cannot be read.</returns>
    internal TimeZoneInfo ReadZone()
    {
        try
        {
            return TimeZoneInfo.FromSerializedString(Zone);
        }
        catch (Exception exception) when (exception is ArgumentException or System.Runtime.Serialization.SerializationException)
        {
            return TimeZoneInfo.Local;
        }
    }
}
