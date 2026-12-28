// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia;

namespace AgentGrid.App.Views;

/// <summary>Assigns bounded deterministic ranks and lanes to a small flowchart.</summary>
internal sealed class MermaidLayout
{
    /// <summary>The fixed node width.</summary>
    internal const double NodeWidth = 124;

    /// <summary>The fixed node height.</summary>
    internal const double NodeHeight = 64;

    /// <summary>The whitespace between ranks.</summary>
    private const double RankGap = 90;

    /// <summary>The whitespace between neighboring lanes.</summary>
    private const double LaneGap = 40;

    /// <summary>The canvas border spacing.</summary>
    private const double Margin = 90;

    /// <summary>The number of outer canvas sides per dimension.</summary>
    private const int BorderSides = 2;

    /// <summary>Initializes a new instance of the <see cref="MermaidLayout"/> class.</summary>
    /// <param name="graph">The bounded graph.</param>
    internal MermaidLayout(MermaidGraph graph)
    {
        const double compactMargin = 10;
        const double compactGap = 34;
        var margin = compactMargin;
        var gap = compactGap;
        foreach (var edge in graph.Edges)
        {
            if (edge.From != edge.To && edge.Label.Length == 0)
            {
                continue;
            }

            margin = Margin;
            gap = RankGap;
            break;
        }

        var ranks = Ranks(graph);
        var maximum = 0;
        foreach (var rank in ranks.Values)
        {
            maximum = Math.Max(maximum, rank);
        }

        var lanes = new Dictionary<int, int>();
        foreach (var node in graph.Nodes)
        {
            var rank = graph.Reverse ? maximum - ranks[node.Id] : ranks[node.Id];
            var lane = lanes.GetValueOrDefault(rank);
            lanes[rank] = lane + 1;
            var x = graph.Horizontal ? rank * (NodeWidth + gap) : lane * (NodeWidth + LaneGap);
            var y = graph.Horizontal ? lane * (NodeHeight + LaneGap) : rank * (NodeHeight + gap);
            Positions[node.Id] = new(margin + x, margin + y);
            Width = Math.Max(Width, x + NodeWidth + (margin * BorderSides));
            Height = Math.Max(Height, y + NodeHeight + (margin * BorderSides));
        }
    }

    /// <summary>Gets the top-left node positions.</summary>
    internal Dictionary<string, Point> Positions { get; } = [with(StringComparer.Ordinal)];

    /// <summary>Gets the bounded canvas width.</summary>
    internal double Width { get; }

    /// <summary>Gets the bounded canvas height.</summary>
    internal double Height { get; }

    /// <summary>Ranks acyclic nodes, then places each cyclic node in stable source order.</summary>
    /// <param name="graph">The graph.</param>
    /// <returns>The node ranks.</returns>
    private static Dictionary<string, int> Ranks(MermaidGraph graph)
    {
        var remaining = new Dictionary<string, int>(StringComparer.Ordinal);
        var ranks = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
        {
            remaining[node.Id] = 0;
            ranks[node.Id] = 0;
        }

        foreach (var edge in graph.Edges)
        {
            remaining[edge.To]++;
        }

        var queue = new Queue<string>();
        foreach (var node in graph.Nodes)
        {
            if (remaining[node.Id] == 0)
            {
                queue.Enqueue(node.Id);
            }
        }

        Visit(graph, queue, remaining, ranks);
        var next = graph.Nodes.Count;
        foreach (var node in graph.Nodes)
        {
            if (remaining[node.Id] <= 0)
            {
                continue;
            }

            ranks[node.Id] = next;
            next++;
        }

        return ranks;
    }

    /// <summary>Visits each acyclic rank without recursion.</summary>
    /// <param name="graph">The graph.</param>
    /// <param name="queue">The ready nodes.</param>
    /// <param name="remaining">The unvisited incoming edges.</param>
    /// <param name="ranks">The resulting ranks.</param>
    private static void Visit(MermaidGraph graph, Queue<string> queue, Dictionary<string, int> remaining, Dictionary<string, int> ranks)
    {
        while (queue.TryDequeue(out var current))
        {
            foreach (var edge in graph.Edges)
            {
                if (edge.From != current)
                {
                    continue;
                }

                ranks[edge.To] = Math.Max(ranks[edge.To], ranks[current] + 1);
                remaining[edge.To]--;
                if (remaining[edge.To] == 0)
                {
                    queue.Enqueue(edge.To);
                }
            }
        }
    }
}
