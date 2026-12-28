// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.App.Services;

namespace AgentGrid.Tests;

/// <summary>Checks bounded logical-record parsing and exact source preservation during one-cell edits.</summary>
internal sealed class DelimitedTableTests
{
    /// <summary>The ordinary CSV file hint.</summary>
    private const string CsvPath = "table.csv";

    /// <summary>The explicit TSV file hint.</summary>
    private const string TsvPath = "table.tsv";

    /// <summary>The expected two-field shape in ordinary fixtures.</summary>
    private const int PairColumns = 2;

    /// <summary>Quoted multiline fields and escaped quotes remain one decoded cell.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ParsesEscapedQuotesAndMultilineCells()
    {
        const int Records = 3;
        const string source = "\"name\",\"note\"\r\n\"alpha\",\"first, second\r\nthird \"\"quoted\"\"\"\nlast,\"\"";
        var table = DelimitedTable.Parse(source, CsvPath);
        await Assert.That(table.Rows).IsEqualTo(Records);
        await Assert.That(table.Columns).IsEqualTo(PairColumns);
        await Assert.That(table.Delimiter).IsEqualTo(',');
        await Assert.That(table.Get(1, 1)).IsEqualTo("first, second\r\nthird \"quoted\"");
        await Assert.That(table.Get(table.Rows - 1, 1)).IsEmpty();
        var edited = table.Replace(1, 0, "ALPHA");
        await Assert.That(edited).IsEqualTo(source.Replace("\"alpha\"", "\"ALPHA\"", StringComparison.Ordinal));
        await Assert.That(table.Get(1, 0)).IsEqualTo("alpha");
    }

    /// <summary>No-op edits retain every original quote, whitespace character, preamble and terminator.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnchangedCellReturnsExactOriginalText()
    {
        const string source = "\uFEFF a ,\" b \"\r\nc,d\ne,f\r";
        var table = DelimitedTable.Parse(source, CsvPath);
        await Assert.That(table.Get(0, 0)).IsEqualTo(" a ");
        await Assert.That(table.Get(0, 1)).IsEqualTo(" b ");
        await Assert.That(ReferenceEquals(table.Replace(0, 0, table.Get(0, 0)), source)).IsTrue();
        await Assert.That(table.Replace(1, 1, "changed")).IsEqualTo(source.Replace("c,d", "c,changed", StringComparison.Ordinal));
    }

    /// <summary>Semicolon detection ignores commas inside quoted values.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DetectsSemicolonOutsideQuotedFields()
    {
        const string source = "first;second\r\n\"a,b,c\";value\r\n";
        var table = DelimitedTable.Parse(source, CsvPath);
        await Assert.That(table.Delimiter).IsEqualTo(';');
        await Assert.That(table.Rows).IsEqualTo(PairColumns);
        await Assert.That(table.Columns).IsEqualTo(PairColumns);
        await Assert.That(table.Get(1, 0)).IsEqualTo("a,b,c");
        await Assert.That(table.Replace(1, 1, "new;value")).IsEqualTo("first;second\r\n\"a,b,c\";\"new;value\"\r\n");
    }

    /// <summary>Numeric decimal commas do not hide a consistent semicolon-separated layout.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DetectsSemicolonWithDecimalCommaValues()
    {
        var table = DelimitedTable.Parse("1,23;2,34\r\n5,67;8,90\r\n", CsvPath);
        await Assert.That(table.Delimiter).IsEqualTo(';');
        await Assert.That(table.Columns).IsEqualTo(PairColumns);
        await Assert.That(table.Get(0, 0)).IsEqualTo("1,23");
        await Assert.That(table.Get(1, 1)).IsEqualTo("8,90");
    }

    /// <summary>Semicolons contained in CSV quoted data never participate in delimiter detection.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task QuotedSemicolonsDoNotChangeCsvDelimiter()
    {
        var table = DelimitedTable.Parse("\"a;b;c\",d\r\n\"e;f;g\",h", CsvPath);
        await Assert.That(table.Delimiter).IsEqualTo(',');
        await Assert.That(table.Columns).IsEqualTo(PairColumns);
        await Assert.That(table.Get(0, 0)).IsEqualTo("a;b;c");
    }

    /// <summary>A TSV extension fixes the delimiter while preserving commas and semicolons as data.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task TsvUsesTabsAndQuotesEditedTabValues()
    {
        const string source = "a\tb;c\r\n\"x\ty\"\t\"z;w\"\n";
        var table = DelimitedTable.Parse(source, TsvPath.ToUpperInvariant());
        await Assert.That(table.Delimiter).IsEqualTo('\t');
        await Assert.That(table.Columns).IsEqualTo(PairColumns);
        await Assert.That(table.Get(1, 0)).IsEqualTo("x\ty");
        await Assert.That(table.Replace(0, 1, "new\tvalue")).IsEqualTo("a\t\"new\tvalue\"\r\n\"x\ty\"\t\"z;w\"\n");
    }

    /// <summary>A replacement containing quotes, newlines and a delimiter is escaped only inside its cell.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReplacementRoundTripsAllSpecialFieldCharacters()
    {
        const string source = "a,b\nx,y\n";
        const string value = "line\r\n\"quoted\",more";
        var table = DelimitedTable.Parse(source, CsvPath);
        var edited = table.Replace(1, 1, value);
        await Assert.That(edited).IsEqualTo("a,b\nx,\"line\r\n\"\"quoted\"\",more\"\n");
        var reparsed = DelimitedTable.Parse(edited, CsvPath);
        await Assert.That(reparsed.Rows).IsEqualTo(PairColumns);
        await Assert.That(reparsed.Columns).IsEqualTo(PairColumns);
        await Assert.That(reparsed.Get(1, 1)).IsEqualTo(value);
        await Assert.That(reparsed.Replace(1, 1, value)).IsEqualTo(edited);
    }

    /// <summary>An edited single-column CSV cannot accidentally become a different separator dialect.</summary>
    /// <param name="value">A value containing another potential separator.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("new;value")]
    [Arguments("new\tvalue")]
    internal async Task ReplacementRetainsSingleColumnDialect(string value)
    {
        var table = DelimitedTable.Parse("original", CsvPath);
        var edited = table.Replace(0, 0, value);
        var reparsed = DelimitedTable.Parse(edited, CsvPath);
        await Assert.That(reparsed.Delimiter).IsEqualTo(',');
        await Assert.That(reparsed.Columns).IsEqualTo(1);
        await Assert.That(reparsed.Get(0, 0)).IsEqualTo(value);
    }

    /// <summary>Missing ragged fields are padded only when a nonempty value is assigned.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RaggedRowsExtendWithoutChangingRecordTerminators()
    {
        const int Columns = 3;
        const int ThirdColumn = 2;
        const string source = "first,second,third\r\nsolo\nlast,,\r";
        var table = DelimitedTable.Parse(source, CsvPath);
        await Assert.That(table.Columns).IsEqualTo(Columns);
        await Assert.That(table.Get(1, ThirdColumn)).IsEmpty();
        await Assert.That(table.Replace(1, ThirdColumn, string.Empty)).IsEqualTo(source);
        await Assert.That(table.Replace(1, ThirdColumn, "expanded")).IsEqualTo("first,second,third\r\nsolo,,expanded\nlast,,\r");
    }

    /// <summary>Explicit blank records and trailing empty fields survive without phantom final rows.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task BlankRecordsAndTrailingFieldsArePreserved()
    {
        const int Records = 3;
        const string source = "\r\n,\n\"\"\r";
        var table = DelimitedTable.Parse(source, CsvPath);
        await Assert.That(table.Rows).IsEqualTo(Records);
        await Assert.That(table.Columns).IsEqualTo(PairColumns);
        await Assert.That(table.Get(0, 1)).IsEmpty();
        await Assert.That(table.Replace(0, 1, "one")).IsEqualTo(",one\r\n,\n\"\"\r");
        await Assert.That(table.Replace(table.Rows - 1, 0, string.Empty)).IsEqualTo(source);
    }

    /// <summary>An empty file has no synthetic records or cells.</summary>
    /// <param name="source">The empty text or text-only preamble.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("\uFEFF")]
    internal async Task EmptySourceHasNoPhantomRecord(string source)
    {
        var table = DelimitedTable.Parse(source, TsvPath);
        await Assert.That(table.Rows).IsEqualTo(0);
        await Assert.That(table.Columns).IsEqualTo(0);
        await Assert.That(table.Delimiter).IsEqualTo('\t');
        await Assert.That(() => table.Get(0, 0)).Throws<ArgumentOutOfRangeException>();
    }

    /// <summary>Malformed quoting is rejected before table editing is offered.</summary>
    /// <param name="source">The malformed text.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("\"unterminated")]
    [Arguments("a\"b,c")]
    [Arguments("\"closed\"tail,next")]
    [Arguments("\"escaped\"\"")]
    [Arguments("binary\0text")]
    internal async Task RejectsMalformedOrBinaryTables(string source) =>
        await Assert.That(() => DelimitedTable.Parse(source, CsvPath)).Throws<IOException>();

    /// <summary>Cell addresses are checked independently of the source's raw shape.</summary>
    /// <param name="row">The invalid zero-based record.</param>
    /// <param name="column">The invalid zero-based column.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(-1, 0)]
    [Arguments(0, -1)]
    [Arguments(1, 0)]
    [Arguments(0, 2)]
    internal async Task RejectsOutOfRangeCellAddresses(int row, int column)
    {
        var table = DelimitedTable.Parse("a,b", CsvPath);
        await Assert.That(() => table.Get(row, column)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => table.Replace(row, column, "value")).Throws<ArgumentOutOfRangeException>();
    }

    /// <summary>Input size, field length, record width and logical record count are bounded.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsOversizedInputShapes()
    {
        const int OverTextLimit = (1024 * 1024) + 1;
        const int OverFieldLimit = 65_537;
        const int ColumnsAtLimit = 256;
        const int OverRowsLimit = 10_001;
        await Assert.That(static () => DelimitedTable.Parse(new('x', OverTextLimit), CsvPath)).Throws<IOException>();
        await Assert.That(static () => DelimitedTable.Parse(new('x', OverFieldLimit), CsvPath)).Throws<IOException>();
        await Assert.That(static () => DelimitedTable.Parse(new(',', ColumnsAtLimit), CsvPath)).Throws<IOException>();
        await Assert.That(static () => DelimitedTable.Parse(new('\n', OverRowsLimit), CsvPath)).Throws<IOException>();
    }

    /// <summary>A wide table cannot bypass the aggregate cell budget through a valid record count.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsExcessiveTotalCells()
    {
        const int Delimiters = 255;
        const int Records = 391;
        var source = new StringBuilder();
        for (var row = 0; row < Records; row++)
        {
            _ = source.Append(',', Delimiters).Append('\n');
        }

        await Assert.That(() => DelimitedTable.Parse(source.ToString(), CsvPath)).Throws<IOException>();
    }

    /// <summary>Escaped output and complete-table expansion are bounded as well as decoded values.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsOversizedReplacementSyntax()
    {
        const int EscapedQuotes = 32_768;
        const int FieldLength = 10_000;
        const int Fields = 100;
        const int MaximumField = 65_536;
        var small = DelimitedTable.Parse("original", CsvPath);
        await Assert.That(() => small.Replace(0, 0, new('"', EscapedQuotes))).Throws<IOException>();
        await Assert.That(() => small.Replace(0, 0, "binary\0value")).Throws<IOException>();
        var values = new string[Fields];
        Array.Fill(values, new('x', FieldLength));
        var large = DelimitedTable.Parse(string.Join(',', values), CsvPath);
        await Assert.That(() => large.Replace(0, 0, new('x', MaximumField))).Throws<IOException>();
    }
}
