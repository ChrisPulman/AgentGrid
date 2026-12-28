// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.ViewModels;

/// <summary>Separates historical comparisons from existing inline feedback on the working file.</summary>
internal sealed partial class GitReviewManager
{
    /// <summary>The immutable result underlying a base comparison.</summary>
    private ReviewComparison? _base;

    /// <summary>The captured versions of the selected turn file.</summary>
    private ReviewTurnDiff? _turnDiff;

    /// <summary>Gets or sets the base branch, tag or commit.</summary>
    public string BaseRef
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            ResetComparison();
        }
    } = "HEAD";

    /// <summary>Gets or sets whether to include working changes.</summary>
    public bool Working
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            ResetComparison();
        }
    } = true;

    /// <summary>Gets or sets whether the comparison ignores whitespace.</summary>
    public bool IgnoreWhitespace
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            ResetComparison();
        }
    }

    /// <summary>Gets or sets whether the user is inspecting a retained turn.</summary>
    public bool UseTurn
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            ResetComparison();
            LoadPaths(value ? Turn?.Paths ?? [] : []);
        }
    }

    /// <summary>Gets retained, completed turns.</summary>
    public ReviewTurn[] Turns { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the selected turn.</summary>
    public ReviewTurn? Turn
    {
        get;
        set
        {
            if (!Set(ref field, value) || !UseTurn)
            {
                return;
            }

            ResetComparison();
            LoadPaths(value?.Paths ?? []);
        }
    }

    /// <summary>Gets changed files for visual or historical review.</summary>
    public string[] Paths { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the path for a visual or turn comparison.</summary>
    public string? ComparePath
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Visual = false;
            if (!UseTurn)
            {
                return;
            }

            ResetComparison();
        }
    }

    /// <summary>Gets the identity of the displayed comparison.</summary>
    public string ComparisonLabel { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the displayed text changes.</summary>
    public DiffLine[] Lines { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets whether to display a snapshot pair.</summary>
    public bool Visual { get; private set => Set(ref field, value); }

    /// <summary>Compares a retained file or the selected revision range.</summary>
    /// <returns>The requested comparison.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CompareAsync() => RunAsync(async token =>
    {
        ResetComparison();
        if (UseTurn)
        {
            var turn = Turn ?? throw new IOException("Choose a retained turn first.");
            var path = ComparePath ?? throw new IOException("Choose a changed file in this turn.");
            _turnDiff = await ReviewTurns.CompareAsync(Root, _place.HostId, turn, path, IgnoreWhitespace, token);
            ShowPatch(_turnDiff.Patch, $"{turn.Label} · {path}");
        }
        else
        {
            _base = await ReviewComparisons.CompareAsync(Root, BaseRef.Trim(), Working, IgnoreWhitespace, token);
            LoadPaths(_base.Paths);
            ShowPatch(_base.Patch, _base.Label);
        }
    });

    /// <summary>Loads the two reviewed versions for the inert renderer.</summary>
    /// <param name="render">The native visual comparison control.</param>
    /// <returns>The visual review.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ShowPairAsync(Action<string, byte[]?, byte[]?> render) => RunAsync(async token =>
    {
        Visual = false;
        var path = ComparePath ?? throw new IOException("Choose an image or HTML file to compare.");
        if (_turnDiff is { } saved)
        {
            render(path, saved.Before, saved.After);
        }
        else
        {
            var comparison = _base ?? throw new IOException("Run Compare before opening the visual review.");
            var pair = await ReviewComparisons.PairAsync(Root, comparison, path, token);
            render(path, pair.Before, pair.After);
        }

        Visual = true;
        Status = $"Visual review · {path}";
    });

    /// <summary>Returns to the text comparison.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ShowText() => Visual = false;

    /// <summary>Selects a changed file from the pinned snapshot.</summary>
    /// <param name="paths">Changed paths.</param>
    private void LoadPaths(string[] paths)
    {
        var current = ComparePath;
        Paths = paths;
        ComparePath = Array.Find(paths, path => path == current) ?? Array.Find(paths, static _ => true);
    }

    /// <summary>Displays numbered rows, keeping file boundaries for multi-file comparisons.</summary>
    /// <param name="patch">The diff from Git.</param>
    /// <param name="label">The comparison identity.</param>
    /// <exception cref="IOException">The patch exceeds the display limit.</exception>
    private void ShowPatch(string patch, string label)
    {
        const int maximumRows = 50_000;
        const int maximumLine = 16_384;
        List<DiffLine> rows = [];
        using var reader = new StringReader(patch);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length > maximumLine || rows.Count >= maximumRows)
            {
                throw new IOException("The patch exceeds 50,000 rows or 16,384 characters per line. Choose a smaller comparison.");
            }

            rows.Add(new(line) { Row = rows.Count + 1 });
        }

        Lines = [.. rows];
        ComparisonLabel = label;
        Status = rows.Count == 0 ? "No differences with the current settings." : label;
    }

    /// <summary>Clears stale snapshots as soon as options change.</summary>
    private void ResetComparison()
    {
        Visual = false;
        _base = null;
        _turnDiff = null;
        Lines = [];
        ComparisonLabel = string.Empty;
        if (UseTurn)
        {
            return;
        }

        LoadPaths([]);
    }
}
