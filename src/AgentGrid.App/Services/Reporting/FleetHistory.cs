// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services.Reporting;

/// <summary>Reads attributed attempts from saved activity, never from natural-language cost summaries.</summary>
/// <param name="Samples">Available cumulative reports.</param>
/// <param name="Legacy">Older task summaries without attribution.</param>
internal sealed record FleetHistory(UsageSample[] Samples, int Legacy)
{
    /// <summary>Collects usage snapshots from retained conversations, including archived tasks.</summary>
    /// <param name="conversations">Master history.</param>
    /// <returns>Available physical attempts and legacy coverage.</returns>
    internal static FleetHistory Read(SavedConversation[] conversations)
    {
        List<UsageSample> samples = [];
        HashSet<Guid> legacy = [];
        foreach (var conversation in conversations)
        {
            foreach (var entry in conversation.Entries)
            {
                if (entry.Activity is not { Title: RunActivity.TaskUsage } usage)
                {
                    continue;
                }

                if (usage.Samples is not { Length: > 0 } reports)
                {
                    _ = legacy.Add(entry.Lane.RunId);
                    continue;
                }

                samples.AddRange(Array.FindAll(reports, Valid));
            }
        }

        return new([.. samples], legacy.Count);
    }

    /// <summary>Exports a saved snapshot without starting Avalonia, a node or a second Master.</summary>
    /// <param name="folder">Master directory.</param>
    /// <param name="arguments">New CSV path, optional year or all, optional monthly.</param>
    /// <returns>Zero for success, two for invalid arguments and one for a read or export failure.</returns>
    internal static int Export(string folder, string[] arguments)
    {
        const int invalidArguments = 2;
        if (!Options(arguments, out var year, out var monthly))
        {
            return invalidArguments;
        }

        try
        {
            var json = File.ReadAllBytes(Path.Combine(folder, "master.json"));
            var settings = JsonSerializer.Deserialize(json, MasterJsonContext.Default.MasterSettings);
            if (settings?.Conversations is not { } saved)
            {
                return 1;
            }

            var policy = FleetPolicy.Load(folder);
            var rows = FleetUsage.Summarize(Read(saved).Samples, policy.Rates, year, monthly);
            FleetCsv.Write(arguments[0], rows);
            return 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException or NotSupportedException)
        {
            return 1;
        }
    }

    /// <summary>Checks all headless export arguments before opening files.</summary>
    /// <param name="arguments">Destination, optional UTC year and optional grouping.</param>
    /// <param name="year">Selected calendar year.</param>
    /// <param name="monthly">Whether to split by month.</param>
    /// <returns>Whether the command is valid.</returns>
    private static bool Options(string[] arguments, out int year, out bool monthly)
    {
        year = 0;
        monthly = arguments is [_, _, "monthly"];
        return arguments is [_] || ((monthly || arguments is [_, _]) && TryYear(arguments[1], out year));
    }

    /// <summary>Validates the UTC year selector.</summary>
    /// <param name="text">Year or all.</param>
    /// <param name="year">Zero to include every year.</param>
    /// <returns>Whether the requested range is supported.</returns>
    private static bool TryYear(string text, out int year)
    {
        year = 0;
        return text == "all" || (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out year) && year > 0 && year <= DateTime.MaxValue.Year);
    }

    /// <summary>Checks required attribution before grouping a peer report.</summary>
    /// <param name="sample">A physical attempt.</param>
    /// <returns>Whether the identity and labels are well formed.</returns>
    private static bool Valid(UsageSample sample) =>
        sample is { Host: not null, Agent: not null, Model: not null, Project: not null, InstallationId.Length: > 0 } && sample.RunId != Guid.Empty && sample.HostId != Guid.Empty;
}
