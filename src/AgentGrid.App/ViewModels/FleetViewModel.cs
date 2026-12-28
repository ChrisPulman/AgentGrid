// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text.Json;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Reporting;

namespace AgentGrid.App.ViewModels;

/// <summary>Reports retained task usage and independently observed account limits.</summary>
internal sealed class FleetViewModel : ViewModel
{
    /// <summary>All UTC years.</summary>
    private const string AllYears = "All years";

    /// <summary>Master configuration directory.</summary>
    private readonly string _folder;

    /// <summary>Latest retained conversations.</summary>
    private readonly Func<SavedConversation[]> _history;

    /// <summary>Current agent installations.</summary>
    private readonly Func<NodeViewModel[]> _nodes;

    /// <summary>Provider prices and quota aliases.</summary>
    private FleetPolicy _policy = new();

    /// <summary>Last snapshot, before filtering.</summary>
    private FleetHistory _snapshot = new([], 0);

    /// <summary>Explicitly imported observations for this window.</summary>
    private QuotaSample[] _external = [];

    /// <summary>Exportable visible rows.</summary>
    private FleetRow[] _visible = [];

    /// <summary>Initializes a new instance of the <see cref="FleetViewModel"/> class.</summary>
    /// <param name="folder">Master directory.</param>
    /// <param name="history">Conversation snapshot provider.</param>
    /// <param name="nodes">Installation snapshot provider.</param>
    internal FleetViewModel(string folder, Func<SavedConversation[]> history, Func<NodeViewModel[]> nodes)
    {
        _folder = folder;
        _history = history;
        _nodes = nodes;
        try
        {
            _policy = FleetPolicy.Load(folder);
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Status = "Could not load reporting.json. Prices and pool mappings are inactive. Review the file before saving.";
        }

        Configuration = _policy.Format();
        Refresh();
    }

    /// <summary>Gets the available UTC years.</summary>
    public string[] Years { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the selected UTC year.</summary>
    public string Year { get; set => Select(ref field, value ?? AllYears); } = AllYears;

    /// <summary>Gets or sets a value indicating whether to split years by month.</summary>
    public bool Monthly { get; set => Select(ref field, value); }

    /// <summary>Gets or sets the dimension filter.</summary>
    public string Filter { get; set => Select(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets aggregate counts and estimated spend.</summary>
    public string Totals { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets estimation and attribution coverage.</summary>
    public string Coverage { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the formatted buckets.</summary>
    public FleetLine[] Rows { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets current account windows.</summary>
    public string[] Quotas { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets the installation keys for configuring pools.</summary>
    public string Identities { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets action feedback.</summary>
    public string Status { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets edited rates and pool membership.</summary>
    public string Configuration { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets local configuration guidance.</summary>
    public string Instructions { get; } = """
        Prices are USD per million tokens. Saving recalculates all years without changing task budgets.
        Example rate  { "model": "small", "input": 1, "output": 4, "cached": 0.25 }
        Example pool  { "hostId": "host GUID", "installationId": "agent ID", "poolId": "work" }
        Assign the same poolId to installations sharing a quota. Never enter credentials.
        """;

    /// <summary>Refreshes live telemetry without resetting imported observations.</summary>
    internal void Refresh()
    {
        _snapshot = FleetHistory.Read(_history());
        SortedSet<int> years = [];
        foreach (var sample in _snapshot.Samples)
        {
            _ = years.Add(sample.Started.UtcDateTime.Year);
        }

        List<string> choices = [AllYears];
        foreach (var year in years)
        {
            choices.Add(year.ToString(CultureInfo.InvariantCulture));
        }

        var previous = Year;
        Years = [.. choices];
        Year = choices.Contains(previous) ? previous : AllYears;
        Rebuild();
        RefreshQuotas();
    }

    /// <summary>Applies a complete validated configuration.</summary>
    internal void SaveConfiguration()
    {
        try
        {
            var next = FleetPolicy.Parse(Configuration);
            next.Save(_folder);
            _policy = next;
            Configuration = next.Format();
            Refresh();
            Status = "Reporting settings saved. Cost estimates use the new prices.";
        }
        catch (InvalidDataException error)
        {
            Status = error.Message;
        }
        catch (JsonException)
        {
            Status = "Check the JSON syntax and field names. Include input, output and cached for each model.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Status = "Could not write reporting settings. Check folder access.";
        }
    }

    /// <summary>Loads external quota observations into this reporting session only.</summary>
    /// <param name="path">Selected JSON path.</param>
    internal void ImportQuotas(string path)
    {
        var result = FleetQuotaImport.Read(path);
        if (result.Error.Length > 0)
        {
            Status = result.Error;
            return;
        }

        _external = result.Samples;
        RefreshQuotas();
        Status = $"Loaded {_external.Length} external observations for this window.";
    }

    /// <summary>Writes only currently selected rows to a new local file.</summary>
    /// <param name="path">New destination.</param>
    internal void Export(string path)
    {
        try
        {
            FleetCsv.Write(path, _visible);
            Status = $"Exported {_visible.Length} rows to CSV.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Status = "Choose a new, writable CSV filename. Existing files are never replaced.";
        }
    }

    /// <summary>Recalculates on a filter change.</summary>
    /// <typeparam name="T">Property type.</typeparam>
    /// <param name="storage">Backing field.</param>
    /// <param name="value">New selection.</param>
    /// <param name="name">Property name.</param>
    private void Select<T>(ref T storage, T value, [System.Runtime.CompilerServices.CallerMemberName] string name = "")
    {
        if (Set(ref storage, value, name))
        {
            Rebuild();
        }
    }

    /// <summary>Combines provider observations with external sources.</summary>
    private void RefreshQuotas()
    {
        List<QuotaSample> observations = [.. _external];
        List<string> identities = [];
        foreach (var node in _nodes())
        {
            observations.AddRange(FleetQuota.FromNodes([node], node.ObservedAt, _policy.Pools));
            identities.Add($"{node.FullName} · {node.HostId:D} / {node.InstallationId}");
        }

        var windows = FleetQuota.Aggregate(observations, TimeProvider.System.GetUtcNow());
        Identities = string.Join(Environment.NewLine, identities);
        Quotas = Array.ConvertAll(windows, static window => window.Details);
    }

    /// <summary>Filters after deduplication and groups by UTC period.</summary>
    private void Rebuild()
    {
        _ = int.TryParse(Year, CultureInfo.InvariantCulture, out var year);
        var rows = FleetUsage.Summarize(_snapshot.Samples, _policy.Rates, year, Monthly);
        var search = Filter.Trim();
        _visible = search.Length == 0
            ? rows
            : Array.FindAll(rows, row => $"{row.Project} {row.Agent} {row.Host} {row.Model} {row.InstallationId}".Contains(search, StringComparison.OrdinalIgnoreCase));
        Rows = Array.ConvertAll(_visible, FleetLine.From);
        Summarize();
    }

    /// <summary>Distinguishes missing and unpriced reports from genuine zeroes.</summary>
    private void Summarize()
    {
        decimal input = 0;
        decimal output = 0;
        decimal cost = 0;
        var runs = 0;
        var reported = 0;
        var priced = 0;
        foreach (var row in _visible)
        {
            runs += row.Runs;
            reported += row.Reports;
            priced += row.Reports - row.UnpricedRuns;
            input += row.InputTokens;
            output += row.OutputTokens;
            cost += Math.Min(decimal.MaxValue - cost, row.EstimatedUsd ?? 0);
        }

        var price = priced > 0 ? $"Estimated USD {cost:N4}" : "No price estimate";
        Totals = runs == 0 ? "No attributed runs in this selection" : $"{runs:N0} runs   ·   {input:N0} input   ·   {output:N0} output   ·   {price}";
        Coverage = $"{reported} reports · {priced} priced · {_snapshot.Legacy} legacy summaries excluded across all years. Unknown cache uses full input price. Estimates exclude billing adjustments.";
    }
}
