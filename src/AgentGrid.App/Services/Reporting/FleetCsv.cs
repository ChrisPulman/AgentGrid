// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;

namespace AgentGrid.App.Services.Reporting;

/// <summary>Writes fleet summaries as spreadsheet-safe CSV.</summary>
internal static class FleetCsv
{
    /// <summary>Creates a new CSV without replacing an existing file.</summary>
    /// <param name="path">Destination file.</param>
    /// <param name="rows">Summary rows to export.</param>
    internal static void Write(string path, FleetRow[] rows)
    {
        const int percentage = 100;
        ArgumentNullException.ThrowIfNull(rows);
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.WriteLine(
            "Year,Month,ProjectId,Project,Agent,Model,HostId,Host,InstallationId,Runs,Finished,Reports,MissingReports,MissingCache,"
            + "InputTokens,OutputTokens,CachedInputTokens,CacheEligibleInputTokens,CachePercentKnown,EstimatedUsd,UnpricedRuns,PartialReports");
        foreach (var row in rows)
        {
            string[] fields =
            [
                Number(row.Year), Number(row.Month), row.ProjectId.ToString("D"), Text(row.Project), Text(row.Agent), Text(row.Model),
                row.HostId.ToString("D"), Text(row.Host), Text(row.InstallationId), Number(row.Runs), Number(row.Finished),
                Number(row.Reports), Number(row.Runs - row.Reports), Number(row.MissingCache), Number(row.InputTokens),
                Number(row.OutputTokens), Number(row.CachedInputTokens), Number(row.CacheEligibleInputTokens),
                row.CacheEligibleInputTokens > 0 ? ((decimal)row.CachedInputTokens * percentage / row.CacheEligibleInputTokens).ToString(CultureInfo.InvariantCulture) : string.Empty,
                row.EstimatedUsd?.ToString(CultureInfo.InvariantCulture) ?? string.Empty, Number(row.UnpricedRuns), Number(row.PartialReports),
            ];
            writer.WriteLine(string.Join(',', fields));
        }
    }

    /// <summary>Formats an integer independently of the user's locale.</summary>
    /// <param name="value">Token or run count.</param>
    /// <returns>Unambiguous number.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Escapes text for CSV and prevents spreadsheet formula interpretation.</summary>
    /// <param name="value">A label from the report.</param>
    /// <returns>Quoted, formula-safe text.</returns>
    private static string Text(string value)
    {
        var index = 0;
        var dangerous = false;
        while (index < value.Length && char.IsWhiteSpace(value[index]))
        {
            dangerous |= value[index] is '\t' or '\r' or '\n';
            index++;
        }

        if (dangerous || (index < value.Length && "=+-@".Contains(value[index], StringComparison.Ordinal)))
        {
            value = $"'{value}";
        }

        var escaped = value.Replace("\"", "\"\"", StringComparison.Ordinal);
        return $"\"{escaped}\"";
    }
}
