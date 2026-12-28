// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services.Diagnostics;

/// <summary>Retains bounded local observation spans without retaining event text.</summary>
/// <param name="time">The monotonic observation clock.</param>
internal sealed class TimingTrace(TimeProvider time)
{
    /// <summary>The maximum retained lanes.</summary>
    private const int MaximumLanes = 128;

    /// <summary>The maximum retained timing samples.</summary>
    private const int MaximumSamples = 256;

    /// <summary>The retention period for samples and inactive lanes.</summary>
    private static readonly TimeSpan Retention = TimeSpan.FromMinutes(15);

    /// <summary>The observed lanes, indexed by opaque identities used only in memory.</summary>
    private readonly Dictionary<(Guid Host, LaneKey Lane), Observation> _lanes = [];

    /// <summary>The bounded completed observation spans.</summary>
    private readonly Queue<Sample> _samples = [];

    /// <summary>Observes one delivered event; these are arrival times, not remote execution times.</summary>
    /// <param name="item">The delivered event.</param>
    internal void Observe(in FeedEvent item)
    {
        if (item.Kind != FeedKind.Phase && item.Kind != FeedKind.Answer)
        {
            return;
        }

        var now = time.GetTimestamp();
        Prune(now);
        var observed = GetObservation((item.HostId, item.Lane), now);

        if (item.Sequence != 0 && item.Sequence <= observed.Sequence)
        {
            return;
        }

        observed.Sequence = Math.Max(observed.Sequence, item.Sequence);
        observed.Last = now;
        if (item.Kind == FeedKind.Phase)
        {
            if (item.Value is PhaseChange change && Enum.IsDefined(change.Phase))
            {
                ObservePhase(observed, item.HostId, change.Phase, now);
            }
        }
        else
        {
            ObserveOutput(observed, item, now);
        }
    }

    /// <summary>Describes only bounded timing aggregates and report-local host aliases.</summary>
    /// <returns>The redacted observation summary.</returns>
    internal string Describe()
    {
        Prune(time.GetTimestamp());
        var text = new StringBuilder("Local observation timings "
            + "(arrival spans; replay may be compressed; not remote execution durations).\n");
        _ = text.Append(
            CultureInfo.InvariantCulture,
            $"Retained samples: {_samples.Count}; tracked lanes: {_lanes.Count}; retention: 15 minutes.\n");
        var aliases = new Dictionary<Guid, int>();
        var totals = new Dictionary<(int Host, string Category), Aggregate>();
        foreach (var sample in _samples)
        {
            ref var alias = ref CollectionsMarshal.GetValueRefOrAddDefault(aliases, sample.Host, out var exists);
            if (!exists)
            {
                alias = aliases.Count;
            }

            var key = (alias, sample.Category);
            ref var total = ref CollectionsMarshal.GetValueRefOrAddDefault(totals, key, out _);
            total = new(
                total.Count + 1,
                total.Elapsed + sample.Milliseconds,
                Math.Max(total.Worst, sample.Milliseconds));
        }

        foreach (var (key, total) in totals)
        {
            _ = text.Append(
                    CultureInfo.InvariantCulture,
                    $"trace host {key.Host} {key.Category}: count={total.Count}; elapsed={total.Elapsed:F1} ms; ")
                .Append(
                    CultureInfo.InvariantCulture,
                    $"mean={total.Elapsed / total.Count:F1} ms; worst={total.Worst:F1} ms\n");
        }

        return text.ToString();
    }

    /// <summary>Removes all observed identities and timings.</summary>
    internal void Clear()
    {
        _lanes.Clear();
        _samples.Clear();
    }

    /// <summary>Records only the first nonempty output observed for a retained lane.</summary>
    /// <param name="observed">The lane observations.</param>
    /// <param name="item">The delivered output event.</param>
    /// <param name="now">The local timestamp.</param>
    private void ObserveOutput(Observation observed, in FeedEvent item, long now)
    {
        if (item.Text is not { Length: > 0 } || observed.HasOutput)
        {
            return;
        }

        Add(item.HostId, "first-output", observed.First, now);
        observed.HasOutput = true;
    }

    /// <summary>Records residence in a phase, allowing pauses, resumes, and terminal-to-active transitions.</summary>
    /// <param name="observed">The lane observations.</param>
    /// <param name="host">The grouping identity.</param>
    /// <param name="phase">The newly observed phase.</param>
    /// <param name="now">The local timestamp.</param>
    private void ObservePhase(Observation observed, Guid host, RunPhase phase, long now)
    {
        if (observed.Phase == phase)
        {
            return;
        }

        if (observed.Phase is { } previous)
        {
            Add(host, previous.ToString(), observed.PhaseStart, now);
        }

        observed.Phase = phase;
        observed.PhaseStart = now;
    }

    /// <summary>Appends a bounded span when the observation clock has not moved backwards.</summary>
    /// <param name="host">The grouping identity.</param>
    /// <param name="category">The trusted category.</param>
    /// <param name="start">The first timestamp.</param>
    /// <param name="now">The ending timestamp.</param>
    private void Add(Guid host, string category, long start, long now)
    {
        if (now < start)
        {
            return;
        }

        if (_samples.Count == MaximumSamples)
        {
            _ = _samples.Dequeue();
        }

        _samples.Enqueue(new(host, category, now, time.GetElapsedTime(start, now).TotalMilliseconds));
    }

    /// <summary>Expires retained samples and idle lanes using local observation time.</summary>
    /// <param name="now">The current timestamp.</param>
    private void Prune(long now)
    {
        while (_samples.TryPeek(out var sample) && time.GetElapsedTime(sample.End, now) >= Retention)
        {
            _ = _samples.Dequeue();
        }

        foreach (var (key, observed) in _lanes)
        {
            if (time.GetElapsedTime(observed.Last, now) >= Retention)
            {
                _ = _lanes.Remove(key);
            }
        }
    }

    /// <summary>Finds or creates bounded scalar observations.</summary>
    /// <param name="key">The opaque lane identity.</param>
    /// <param name="now">The observation timestamp.</param>
    /// <returns>The lane observations.</returns>
    private Observation GetObservation((Guid Host, LaneKey Lane) key, long now)
    {
        ref var entry = ref CollectionsMarshal.GetValueRefOrAddDefault(_lanes, key, out _);
        entry ??= new(now);
        var observed = entry;
        MakeRoom(observed);
        return observed;
    }

    /// <summary>Evicts the least recently observed lane after accepting another identity.</summary>
    /// <param name="current">The new lane must survive timestamp ties.</param>
    private void MakeRoom(Observation current)
    {
        if (_lanes.Count <= MaximumLanes)
        {
            return;
        }

        var oldest = long.MaxValue;
        (Guid Host, LaneKey Lane) candidate = default;
        foreach (var (key, observed) in _lanes)
        {
            if (observed == current || (candidate != default && observed.Last >= oldest))
            {
                continue;
            }

            oldest = observed.Last;
            candidate = key;
        }

        _ = _lanes.Remove(candidate);
    }

    /// <summary>Contains aggregate scalar observation statistics.</summary>
    /// <param name="Count">The sample count.</param>
    /// <param name="Elapsed">The summed milliseconds.</param>
    /// <param name="Worst">The largest sample in milliseconds.</param>
    private readonly record struct Aggregate(int Count, double Elapsed, double Worst);

    /// <summary>Contains a bounded timing sample without user content.</summary>
    /// <param name="Host">The in-memory grouping identity.</param>
    /// <param name="Category">The trusted timing category.</param>
    /// <param name="End">The observation timestamp.</param>
    /// <param name="Milliseconds">The local elapsed time.</param>
    private readonly record struct Sample(Guid Host, string Category, long End, double Milliseconds);

    /// <summary>Contains only scalar observation state for one lane.</summary>
    /// <param name="first">The first arrival timestamp.</param>
    private sealed class Observation(long first)
    {
        /// <summary>Gets the first retained arrival.</summary>
        internal long First { get; } = first;

        /// <summary>Gets or sets the latest arrival.</summary>
        internal long Last { get; set; } = first;

        /// <summary>Gets or sets the last nonzero sequence.</summary>
        internal uint Sequence { get; set; }

        /// <summary>Gets or sets the most recently observed phase.</summary>
        internal RunPhase? Phase { get; set; }

        /// <summary>Gets or sets when the current phase was observed.</summary>
        internal long PhaseStart { get; set; } = first;

        /// <summary>Gets or sets a value indicating whether output has already been observed.</summary>
        internal bool HasOutput { get; set; }
    }
}
