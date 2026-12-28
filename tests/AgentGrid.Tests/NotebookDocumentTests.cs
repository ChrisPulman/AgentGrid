// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;
using AgentGrid.App.Services;

namespace AgentGrid.Tests;

/// <summary>Checks bounded inert notebook previews and exact reviewed-result patching without execution.</summary>
internal sealed class NotebookDocumentTests
{
    /// <summary>Notebook metadata member.</summary>
    private const string MetadataMember = "metadata";

    /// <summary>Notebook cell array member.</summary>
    private const string CellsMember = "cells";

    /// <summary>Cell source member.</summary>
    private const string SourceMember = "source";

    /// <summary>The first code-cell position in the multi-cell fixture.</summary>
    private const int CodeIndex = 1;

    /// <summary>The final code-cell position in the multi-cell fixture.</summary>
    private const int LastCodeIndex = 3;

    /// <summary>The number of cells retained by the fixture.</summary>
    private const int FixtureCells = 4;

    /// <summary>The original inert standard output.</summary>
    private const string OriginalOutput = "old\n";

    /// <summary>The reviewed result, deliberately containing markup as plain text.</summary>
    private const string ReviewedOutput = "reviewed <script>alert(1)</script>\n";

    /// <summary>A notebook containing untouched metadata, Unicode and multiple output formats.</summary>
    private const string Fixture = """
        {
          "metadata": { "custom": { "label": "Ω 😀", "number": 1.20e+2 }, "cells": [{"source":"metadata only"}] },
          "nbformat": 4,
          "nbformat_minor": 5,
          "cells": [
            { "cell_type": "markdown", "metadata": { "keep": true }, "source": ["# Title\n", "<script>inert</script>"] },
            { "cell_type": "code", "id": "code-Ω", "metadata": { "custom": ["a", "b"] }, "source": ["print(\"hello\")\n"],
              "outputs": [{"output_type":"stream","name":"stdout","text":["old\n"]}], "execution_count": null },
            { "cell_type": "raw", "metadata": { "format": "text/plain" }, "source": "raw source" },
            { "cell_type": "code", "metadata": { "foreign": true }, "source": "untouched",
              "outputs": [{"output_type":"display_data","data":{"text/html":"<script>other()</script>","text/plain":["keep\n"]},"metadata":{"x":1}}], "execution_count": 7 }
          ]
        }
        """;

    /// <summary>Parsing exposes only inert source and bounded plain text without interpreting notebook metadata.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ParsesV4CellsWithoutRenderingRichContent()
    {
        var notebook = NotebookDocument.Parse(Fixture);
        await Assert.That(notebook.Cells.Length).IsEqualTo(FixtureCells);
        await Assert.That(notebook.Cells[0].Kind).IsEqualTo("markdown");
        await Assert.That(notebook.Cells[0].Source).IsEqualTo("# Title\n<script>inert</script>");
        await Assert.That(notebook.Cells[CodeIndex].Source).IsEqualTo("print(\"hello\")\n");
        await Assert.That(notebook.Cells[CodeIndex].Output).IsEqualTo(OriginalOutput);
        await Assert.That(notebook.Cells[CodeIndex].ExecutionCount).IsNull();
        await Assert.That(notebook.Cells[LastCodeIndex].Output).IsEqualTo("keep\n");
        await Assert.That(notebook.Cells[LastCodeIndex].Output).DoesNotContain("other()");
    }

    /// <summary>Result patching retains unrelated raw JSON exactly, including formatting and Unicode offsets.</summary>
    /// <param name="preamble">Whether the input text carries a leading preamble character.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task ReviewedOutputChangesOnlySelectedResultMembers(bool preamble)
    {
        var source = preamble ? $"\uFEFF{Fixture}" : Fixture;
        var notebook = NotebookDocument.Parse(source);
        var updated = notebook.WithResult(CodeIndex, ReviewedOutput, 1, false);
        using var before = JsonDocument.Parse(Fixture);
        using var after = JsonDocument.Parse(preamble ? updated[1..] : updated);
        await Assert.That(updated.StartsWith('\uFEFF')).IsEqualTo(preamble);
        await Assert.That(after.RootElement.GetProperty(MetadataMember).GetRawText()).IsEqualTo(before.RootElement.GetProperty(MetadataMember).GetRawText());
        var originalCell = before.RootElement.GetProperty(CellsMember)[CodeIndex];
        var patchedCell = after.RootElement.GetProperty(CellsMember)[CodeIndex];
        await Assert.That(patchedCell.GetProperty(MetadataMember).GetRawText()).IsEqualTo(originalCell.GetProperty(MetadataMember).GetRawText());
        await Assert.That(patchedCell.GetProperty(SourceMember).GetRawText()).IsEqualTo(originalCell.GetProperty(SourceMember).GetRawText());
        await Assert.That(after.RootElement.GetProperty(CellsMember)[LastCodeIndex].GetRawText()).IsEqualTo(before.RootElement.GetProperty(CellsMember)[LastCodeIndex].GetRawText());
        await Assert.That(after.RootElement.GetProperty(CellsMember)[0].GetRawText()).IsEqualTo(before.RootElement.GetProperty(CellsMember)[0].GetRawText());
        var result = patchedCell.GetProperty("outputs")[0];
        await Assert.That(result.GetProperty("output_type").GetString()).IsEqualTo("stream");
        await Assert.That(result.GetProperty("text").GetString()).IsEqualTo(ReviewedOutput);
        await Assert.That(result.TryGetProperty("data", out _)).IsFalse();
        var reparsed = NotebookDocument.Parse(updated);
        await Assert.That(reparsed.Cells[CodeIndex].Output).IsEqualTo(ReviewedOutput);
        await Assert.That(reparsed.Cells[CodeIndex].ExecutionCount).IsEqualTo(1);
        await Assert.That(notebook.Cells[CodeIndex].Output).IsEqualTo(OriginalOutput);
    }

    /// <summary>Failures are stored as standard text-only error records without rich MIME objects.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task FailedResultIsInertErrorText()
    {
        const int Count = 2;
        var updated = NotebookDocument.Parse(Fixture).WithResult(CodeIndex, ReviewedOutput, Count, true);
        using var json = JsonDocument.Parse(updated);
        var output = json.RootElement.GetProperty(CellsMember)[CodeIndex].GetProperty("outputs")[0];
        await Assert.That(output.GetProperty("output_type").GetString()).IsEqualTo("error");
        await Assert.That(output.GetProperty("evalue").GetString()).IsEqualTo(ReviewedOutput);
        await Assert.That(output.GetProperty("traceback").GetArrayLength()).IsEqualTo(0);
        var reparsed = NotebookDocument.Parse(updated);
        await Assert.That(reparsed.Cells[CodeIndex].Output).IsEqualTo(ReviewedOutput);
        await Assert.That(reparsed.Cells[CodeIndex].ExecutionCount).IsEqualTo(Count);
    }

    /// <summary>Absent standard result members can be added without rebuilding cell metadata or source.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AddsMissingResultMembersWithoutLosingMetadata()
    {
        const string cell = """{ "cell_type": "code", "source": [], "metadata": { "preserve": [1, 2, 3] } }""";
        var notebook = NotebookDocument.Parse(Notebook(cell));
        var updated = notebook.WithResult(0, ReviewedOutput, 1, false);
        using var before = JsonDocument.Parse(Notebook(cell));
        using var after = JsonDocument.Parse(updated);
        var original = before.RootElement.GetProperty(CellsMember)[0].GetProperty(MetadataMember).GetRawText();
        await Assert.That(after.RootElement.GetProperty(CellsMember)[0].GetProperty(MetadataMember).GetRawText()).IsEqualTo(original);
        var reparsed = NotebookDocument.Parse(updated);
        await Assert.That(reparsed.Cells[0].Output).IsEqualTo(ReviewedOutput);
        await Assert.That(reparsed.Cells[0].ExecutionCount).IsEqualTo(1);
    }

    /// <summary>Rich MIME records without a plain alternative produce an inert omission marker.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OmitsHtmlJavascriptImagesAndWidgets()
    {
        const string cell = """
            {"cell_type":"code","source":"pass","outputs":[{"output_type":"display_data","data":{
            "text/html":"<img src='https://example.invalid/image' onerror='active()'>",
            "application/javascript":"active()",
            "image/png":"arbitrary-base64",
            "application/vnd.jupyter.widget-view+json":{"model_id":"untrusted"}
            },"metadata":{}}],"execution_count":null}
            """;
        var notebook = NotebookDocument.Parse(Notebook(cell));
        await Assert.That(notebook.Cells[0].Output).IsEqualTo("[Non-text output omitted]");
        await Assert.That(notebook.Cells[0].Output).DoesNotContain("active()");
        await Assert.That(notebook.Cells[0].Output).DoesNotContain("https://");
    }

    /// <summary>Terminal controls are saved and displayed as visible text rather than active escape bytes.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MakesTerminalControlsVisible()
    {
        var updated = NotebookDocument.Parse(Fixture).WithResult(CodeIndex, "before\u001B[31mred\u0008after", 1, false);
        var output = NotebookDocument.Parse(updated).Cells[CodeIndex].Output;
        await Assert.That(output).IsEqualTo("before\\u001B[31mred\\u0008after");
        await Assert.That(output.Contains('\u001B')).IsFalse();
        await Assert.That(output.Contains('\u0008')).IsFalse();
    }

    /// <summary>Bridge-sized astral output plus its truncation notice persists and reparses without data loss.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PersistsFullBridgeSizedUnicodeOutput()
    {
        const int Scalars = 32_768;
        var output = new StringBuilder();
        for (var index = 0; index < Scalars; index++)
        {
            _ = output.Append("😀");
        }

        _ = output.Append("\n[Output truncated]");
        var reviewed = output.ToString();
        var updated = NotebookDocument.Parse(Fixture).WithResult(CodeIndex, reviewed, 1, false);
        await Assert.That(NotebookDocument.Parse(updated).Cells[CodeIndex].Output).IsEqualTo(reviewed);
    }

    /// <summary>Service-sized control output remains bounded after inert escaping and a second parse.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PersistsFullServiceSizedControlOutputSafely()
    {
        const int Characters = 65_536;
        var reviewed = new string('\u001B', Characters);
        var updated = NotebookDocument.Parse(Fixture).WithResult(CodeIndex, reviewed, 1, false);
        var parsed = NotebookDocument.Parse(updated).Cells[CodeIndex].Output;
        await Assert.That(parsed.Contains('\u001B')).IsFalse();
        await Assert.That(parsed.StartsWith("\\u001B", StringComparison.Ordinal)).IsTrue();
        await Assert.That(parsed.Length).IsEqualTo(Characters * "\\u001B".Length);
    }

    /// <summary>An empty notebook is valid and offers no executable cell.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task EmptyNotebookHasNoSyntheticCells()
    {
        var notebook = NotebookDocument.Parse(Notebook(string.Empty));
        await Assert.That(notebook.Cells).IsEmpty();
        await Assert.That(() => notebook.WithResult(0, string.Empty, 0, false)).Throws<ArgumentOutOfRangeException>();
    }

    /// <summary>Consumers cannot turn a markdown cell into an executable patch target by replacing their view.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CellViewsDoNotGrantResultPatchAuthority()
    {
        var notebook = NotebookDocument.Parse(Fixture);
        var changed = notebook.Cells.SetItem(0, new("code", "not executed", string.Empty, null));
        await Assert.That(changed[0].Kind).IsEqualTo("code");
        await Assert.That(notebook.Cells[0].Kind).IsEqualTo("markdown");
        await Assert.That(() => notebook.WithResult(0, ReviewedOutput, 1, false)).Throws<IOException>();
        await Assert.That(() => notebook.WithResult(CodeIndex, ReviewedOutput, -1, false)).Throws<IOException>();
    }

    /// <summary>Malformed, ambiguous or unsupported structural JSON is rejected.</summary>
    /// <param name="json">The invalid notebook JSON.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("{incomplete")]
    [Arguments("""{"nbformat":3,"cells":[]}""")]
    [Arguments("""{"nbformat":"4","cells":[]}""")]
    [Arguments("""{"nbformat":4,"cells":[],"cells":[]}""")]
    [Arguments("""{"nbformat":4,"cells":[null]}""")]
    [Arguments("""{"nbformat":4,"cells":[{"cell_type":"widget","source":[]}]}""")]
    [Arguments("""{"nbformat":4,"cells":[{"cell_type":"code","source":{},"outputs":[]}]}""")]
    [Arguments("""{"nbformat":4,"cells":[{"cell_type":"code","source":[7],"outputs":[]}]}""")]
    [Arguments("""{"nbformat":4,"cells":[{"cell_type":"code","source":[],"execution_count":-1}]}""")]
    [Arguments("""{"nbformat":4,"cells":[{"cell_type":"code","source":[],"outputs":{}}]}""")]
    [Arguments("""{"nbformat":4,"cells":[{"cell_type":"code","source":[],"source":[],"outputs":[]}]}""")]
    internal async Task RejectsInvalidStructuralData(string json) =>
        await Assert.That(() => NotebookDocument.Parse(json)).Throws<IOException>();

    /// <summary>Notebook size, cell count and individual source limits are enforced before rendering.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsOversizedNotebookShapes()
    {
        const int OverNotebookBytes = (1024 * 1024) + 1;
        const int OverCells = 1001;
        const int OverSource = 128_001;
        await Assert.That(static () => NotebookDocument.Parse(new('x', OverNotebookBytes))).Throws<IOException>();
        const string cell = """{"cell_type":"code","source":[]}""";
        var cells = new string[OverCells];
        Array.Fill(cells, cell);
        var many = Notebook(string.Join(',', cells));
        await Assert.That(() => NotebookDocument.Parse(many)).Throws<IOException>();
        var largeSource = Notebook($$"""{"cell_type":"code","source":"{{new string('x', OverSource)}}"}""");
        await Assert.That(() => NotebookDocument.Parse(largeSource)).Throws<IOException>();
    }

    /// <summary>A reviewed result cannot bypass the bounded output policy.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsOversizedReviewedOutput()
    {
        const int OverReview = (128 * 1024) + 1;
        var notebook = NotebookDocument.Parse(Fixture);
        await Assert.That(() => notebook.WithResult(CodeIndex, new('x', OverReview), 1, false)).Throws<IOException>();
        await Assert.That(notebook.Cells[CodeIndex].Output).IsEqualTo(OriginalOutput);
    }

    /// <summary>Malformed Unicode cannot be silently substituted while saving a reviewed result.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsUnpairedOutputSurrogates()
    {
        var notebook = NotebookDocument.Parse(Fixture);
        var invalid = new string('\uD800', 1);
        await Assert.That(() => notebook.WithResult(CodeIndex, invalid, 1, false)).Throws<IOException>();
        await Assert.That(notebook.Cells[CodeIndex].Output).IsEqualTo(OriginalOutput);
    }

    /// <summary>Builds notebook JSON from fixed, already encoded synthetic cell fragments.</summary>
    /// <param name="cells">The comma-separated cell objects.</param>
    /// <returns>A minimal v4 notebook.</returns>
    private static string Notebook(string cells) => $$"""{"nbformat":4,"nbformat_minor":5,"metadata":{"keep":true},"cells":[{{cells}}]}""";
}
