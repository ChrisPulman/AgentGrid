// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace AgentGrid.App.Views;

/// <summary>Parses a bounded, inert Mermaid flowchart subset.</summary>
internal sealed partial class MermaidGraph
{
    /// <summary>The maximum source length.</summary>
    private const int MaximumSource = 16_000;

    /// <summary>The maximum node count.</summary>
    private const int MaximumNodes = 40;

    /// <summary>The maximum edge count.</summary>
    private const int MaximumEdges = 80;

    /// <summary>The nodes in stable source order.</summary>
    private readonly Dictionary<string, MermaidNode> _nodes = [with(StringComparer.Ordinal)];

    /// <summary>The connections in stable source order.</summary>
    private readonly List<MermaidEdge> _edges = [];

    /// <summary>Gets the literal nodes.</summary>
    internal IReadOnlyCollection<MermaidNode> Nodes => _nodes.Values;

    /// <summary>Gets the literal connections.</summary>
    internal IReadOnlyList<MermaidEdge> Edges => _edges;

    /// <summary>Gets a value indicating whether ranks run horizontally.</summary>
    internal bool Horizontal { get; private set; }

    /// <summary>Gets a value indicating whether the rank order is reversed.</summary>
    internal bool Reverse { get; private set; }

    /// <summary>Parses a supported flowchart without scripts, links, HTML or external services.</summary>
    /// <param name="source">The Mermaid source.</param>
    /// <returns>The bounded graph.</returns>
    /// <exception cref="IOException">The source is oversized, malformed or uses unsupported features.</exception>
    internal static MermaidGraph Parse(string source)
    {
        if (source.Length > MaximumSource)
        {
            throw new IOException("Mermaid preview supports at most 16,000 source characters.");
        }

        var statements = Statements(source);
        if (statements.Count == 0 || !Header().IsMatch(statements[0]))
        {
            throw new IOException("Mermaid preview supports flowchart or graph with TD, TB, BT, LR or RL direction.");
        }

        var direction = Header().Match(statements[0]).Groups["direction"].Value;
        var graph = new MermaidGraph { Horizontal = direction is "LR" or "RL", Reverse = direction is "RL" or "BT" };
        for (var index = 1; index < statements.Count; index++)
        {
            graph.Statement(statements[index]);
        }

        return graph.Nodes.Count == 0 ? throw new IOException("The flowchart has no nodes.") : graph;
    }

    /// <summary>Splits the bounded source into independent declarations.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The non-comment declarations.</returns>
    /// <exception cref="IOException">The source contains an initialization directive.</exception>
    private static List<string> Statements(string source)
    {
        var result = new List<string>();
        foreach (var line in source.Split('\n'))
        {
            if (line.TrimStart().StartsWith("%%{", StringComparison.Ordinal))
            {
                throw new IOException("Mermaid initialization directives are not supported by the native preview.");
            }

            if (line.TrimStart().StartsWith("%%", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var part in line.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (part.Length > 0)
                {
                    result.Add(part);
                }
            }
        }

        return result;
    }

    /// <summary>Gets the supported graph declaration.</summary>
    /// <returns>The source-generated matcher.</returns>
    [GeneratedRegex("^(?:flowchart|graph)\\s+(?<direction>TD|TB|BT|LR|RL)$", RegexOptions.CultureInvariant)]
    private static partial Regex Header();

    /// <summary>Gets an anchored node declaration.</summary>
    /// <returns>The source-generated matcher.</returns>
    [GeneratedRegex(
        """\G\s*(?<id>[A-Za-z_]\w*)(?:\s*(?:\[(?<box>[^\]\r\n]{0,160})\]|\(\((?<circle>[^)\r\n]{0,160})\)\)"""
        + """|\((?<round>[^)\r\n]{0,160})\)|\{(?<decision>[^}\r\n]{0,160})\}))?""",
        RegexOptions.CultureInvariant)]
    private static partial Regex NodePattern();

    /// <summary>Gets an anchored connection declaration.</summary>
    /// <returns>The source-generated matcher.</returns>
    [GeneratedRegex(
        """\G\s*(?:(?<arrow>-->|---|==>|-\.->)(?:\|(?<label>[^|\r\n]{0,160})\|)?|--\s+(?<word>[^;\r\n]{1,160}?)\s+-->)\s*""",
        RegexOptions.CultureInvariant)]
    private static partial Regex EdgePattern();

    /// <summary>Finds the explicitly supplied node shape.</summary>
    /// <param name="match">The declaration match.</param>
    /// <returns>The shape, or an empty string for an identifier reference.</returns>
    private static string Shape(Match match)
    {
        foreach (var name in new[] { "box", "circle", "round", "decision" })
        {
            if (match.Groups[name].Success)
            {
                return name;
            }
        }

        return string.Empty;
    }

    /// <summary>Removes Mermaid label quotes without interpreting label markup.</summary>
    /// <param name="text">The label.</param>
    /// <returns>The literal visible text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Label(string text) => text.Trim().Trim('"');

    /// <summary>Reads a node and any chained edges.</summary>
    /// <param name="statement">The declaration.</param>
    /// <exception cref="IOException">The declaration is unsupported or exceeds graph bounds.</exception>
    private void Statement(string statement)
    {
        var index = 0;
        var from = Node(statement, ref index);
        while (index < statement.Length && !string.IsNullOrWhiteSpace(statement[index..]))
        {
            var edge = EdgePattern().Match(statement, index);
            if (!edge.Success || edge.Index != index || _edges.Count >= MaximumEdges)
            {
                throw new IOException("Unsupported Mermaid connection or more than 80 edges.");
            }

            index += edge.Length;
            var to = Node(statement, ref index);
            var label = edge.Groups["label"].Success ? edge.Groups["label"].Value : edge.Groups["word"].Value;
            _edges.Add(new(from, to, Label(label), edge.Groups["arrow"].Value != "---"));
            from = to;
        }
    }

    /// <summary>Reads one literal node and retains explicit labels on later references.</summary>
    /// <param name="statement">The declaration.</param>
    /// <param name="index">The current source offset.</param>
    /// <returns>The node identifier.</returns>
    /// <exception cref="IOException">The node is unsupported or exceeds graph bounds.</exception>
    private string Node(string statement, ref int index)
    {
        var match = NodePattern().Match(statement, index);
        if (!match.Success || match.Index != index)
        {
            throw new IOException("Unsupported Mermaid node. Use identifiers and literal box, round, circle or decision labels.");
        }

        index += match.Length;
        var id = match.Groups["id"].Value;
        var shape = Shape(match);
        if (!_nodes.ContainsKey(id) && _nodes.Count >= MaximumNodes)
        {
            throw new IOException("Mermaid preview supports at most 40 nodes.");
        }

        if (shape.Length > 0 || !_nodes.ContainsKey(id))
        {
            var label = shape.Length > 0 ? Label(match.Groups[shape].Value) : id;
            _nodes[id] = new(id, label, shape);
        }

        return id;
    }
}
