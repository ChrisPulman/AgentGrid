// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace AgentGrid.Tests;

/// <summary>Verifies bounded, inert native Mermaid flowchart previews.</summary>
[NotInParallel]
internal sealed class MermaidDiagramTests
{
    /// <summary>A branching flowchart with explicit and chained labels.</summary>
    private const string Diagram = "flowchart TD\nA[Start] --> B{Ready?}\nB -->|yes| C(Done)\nB -- retry --> D((Wait))\nD --> B";

    /// <summary>Labels, references and supported shape declarations survive parsing.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ParsesBranchingLabeledFlowchart()
    {
        const int nodes = 4;
        const int edges = 4;
        var graph = MermaidGraph.Parse(Diagram);
        await Assert.That(graph.Nodes.Count).IsEqualTo(nodes);
        await Assert.That(graph.Edges.Count).IsEqualTo(edges);
        await Assert.That(graph.Edges[1].Label).IsEqualTo("yes");
        await Assert.That(graph.Edges[2].Label).IsEqualTo("retry");
        await Assert.That(graph.Horizontal).IsFalse();
        var labels = new HashSet<string>();
        foreach (var node in graph.Nodes)
        {
            _ = labels.Add(node.Label);
        }

        await Assert.That(labels.Contains("Start")).IsTrue();
        await Assert.That(labels.Contains("Ready?")).IsTrue();
        await Assert.That(labels.Contains("Done")).IsTrue();
        await Assert.That(labels.Contains("Wait")).IsTrue();
    }

    /// <summary>Each declared flow direction controls deterministic node positions.</summary>
    /// <param name="direction">The declared direction.</param>
    /// <param name="horizontal">Whether ranks are horizontal.</param>
    /// <param name="reverse">Whether ranks run in reverse.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("TD", false, false)]
    [Arguments("TB", false, false)]
    [Arguments("BT", false, true)]
    [Arguments("LR", true, false)]
    [Arguments("RL", true, true)]
    internal async Task RespectsDirection(string direction, bool horizontal, bool reverse)
    {
        var graph = MermaidGraph.Parse($"graph {direction}; A[First] --> B[Second] --> C[Third]");
        var layout = new MermaidLayout(graph);
        var first = layout.Positions["A"];
        var last = layout.Positions["C"];
        var delta = horizontal ? last.X - first.X : last.Y - first.Y;
        await Assert.That(delta < 0).IsEqualTo(reverse);
        await Assert.That(layout.Width).IsGreaterThan(0);
        await Assert.That(layout.Height).IsGreaterThan(0);
    }

    /// <summary>Unsupported diagram families and executable Mermaid directives fail explicitly.</summary>
    /// <param name="source">The unsupported source.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("sequenceDiagram\nAlice->>Bob: Hello")]
    [Arguments("flowchart TD\nclick A callback")]
    [Arguments("%%{init: {'securityLevel':'loose'}}%%\nflowchart TD\nA")]
    [Arguments("flowchart TD\nsubgraph Group\nA\nend")]
    [Arguments("flowchart TD\nA[Unclosed --> B")]
    [Arguments("flowchart TD")]
    internal async Task RejectsUnsupportedSyntax(string source) => await Assert.That(() => MermaidGraph.Parse(source)).Throws<IOException>();

    /// <summary>Source, node and edge limits fail before native drawing.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsOversizedGraphs()
    {
        const int tooLong = 16_001;
        const int tooManyNodes = 41;
        const int tooManyEdges = 81;
        await Assert.That(static () => MermaidGraph.Parse(new('x', tooLong))).Throws<IOException>();
        var nodes = new StringBuilder("flowchart LR\n");
        for (var index = 0; index < tooManyNodes; index++)
        {
            _ = nodes.AppendLine($"N{index}[Node {index}]");
        }

        await Assert.That(() => MermaidGraph.Parse(nodes.ToString())).Throws<IOException>();
        var edges = new StringBuilder("flowchart TD\n");
        for (var index = 0; index < tooManyEdges; index++)
        {
            _ = edges.AppendLine("A --> B");
        }

        await Assert.That(() => MermaidGraph.Parse(edges.ToString())).Throws<IOException>();
    }

    /// <summary>Native previews display literal node and edge labels in both themes.</summary>
    /// <param name="dark">Whether to render the dark palette.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RendersNativeLabels(bool dark) => HeadlessApp.RunAsync(async () =>
    {
        const int width = 500;
        const int height = 360;
        var control = MermaidDiagram.Render(Diagram);
        var window = new Window { Content = control, Width = width, Height = height, RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light };
        try
        {
            window.Show();
            window.UpdateLayout();
            var labels = new HashSet<string>();
            foreach (var child in control.GetVisualDescendants())
            {
                if (child is TextBlock { Text: { } text })
                {
                    _ = labels.Add(text);
                }
            }

            await Assert.That(control).IsTypeOf<ScrollViewer>();
            await Assert.That(labels.Contains("Start")).IsTrue();
            await Assert.That(labels.Contains("Ready?")).IsTrue();
            await Assert.That(labels.Contains("yes")).IsTrue();
            await Assert.That(labels.Contains("retry")).IsTrue();
        }
        finally
        {
            window.Close();
        }
    });
}
