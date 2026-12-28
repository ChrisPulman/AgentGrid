// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;

namespace AgentGrid.App.Services;

/// <summary>Parses a bounded delimited-text snapshot while retaining every unmodified source span.</summary>
internal sealed class DelimitedTable
{
    /// <summary>The maximum number of UTF-16 units in a table snapshot.</summary>
    private const int MaximumTextCharacters = 1024 * 1024;

    /// <summary>The maximum number of parsed cells across records.</summary>
    private const int MaximumCells = 100_000;

    /// <summary>The maximum raw characters in one field, including quotes.</summary>
    private const int MaximumFieldCharacters = 65_536;

    /// <summary>The maximum logical records inspected for delimiter discovery.</summary>
    private const int DetectionRows = 32;

    /// <summary>Characters quoted to retain both field syntax and separator detection after editing.</summary>
    private static readonly SearchValues<char> _quotedCharacters = SearchValues.Create("\",;\t\r\n");

    /// <summary>The exact original source, including its optional text preamble.</summary>
    private readonly string _text;

    /// <summary>The logical records and their exact field spans.</summary>
    private readonly Row[] _rows;

    /// <summary>The total parsed field count, excluding ragged padding.</summary>
    private readonly int _cellCount;

    /// <summary>Initializes a new instance of the <see cref="DelimitedTable"/> class.</summary>
    /// <param name="text">The untouched source.</param>
    /// <param name="delimiter">The selected separator.</param>
    /// <param name="rows">The parsed logical records.</param>
    private DelimitedTable(string text, char delimiter, Row[] rows)
    {
        _text = text;
        _rows = rows;
        Delimiter = delimiter;
        foreach (var row in rows)
        {
            Columns = Math.Max(Columns, row.Cells.Length);
            _cellCount += row.Cells.Length;
        }
    }

    /// <summary>Gets the logical record count, including explicit blank records.</summary>
    public int Rows => _rows.Length;

    /// <summary>Gets the widest record's field count.</summary>
    public int Columns { get; }

    /// <summary>Gets comma, semicolon or tab.</summary>
    public char Delimiter { get; }

    /// <summary>Parses CSV or TSV without normalizing quoting, terminators or untouched fields.</summary>
    /// <param name="text">The complete decoded source text.</param>
    /// <param name="path">The file name used to recognize an explicit TSV separator.</param>
    /// <returns>The immutable table snapshot.</returns>
    /// <exception cref="IOException">The input is malformed, binary or exceeds a table limit.</exception>
    internal static DelimitedTable Parse(string text, string path)
    {
        if (text is null || text.Length > MaximumTextCharacters || text.Contains('\0', StringComparison.Ordinal))
        {
            throw new IOException("Open at most 1,048,576 characters of delimited text without binary content.");
        }

        var delimiter = string.Equals(Path.GetExtension(path), ".tsv", StringComparison.OrdinalIgnoreCase) ? '\t' : DetectDelimiter(text);
        var prefix = text.StartsWith('\uFEFF') ? 1 : 0;
        return new(text, delimiter, new Parser(text, delimiter, prefix).ReadRows());
    }

    /// <summary>Returns decoded field text, or empty for a missing field in a ragged record.</summary>
    /// <param name="row">The zero-based logical record.</param>
    /// <param name="column">The zero-based rectangular column.</param>
    /// <returns>The decoded cell value.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The address is outside the table.</exception>
    internal string Get(int row, int column)
    {
        CheckAddress(row, column);
        var cells = _rows[row].Cells;
        return column < cells.Length ? cells[column].Value : string.Empty;
    }

    /// <summary>Returns a new source string with only one field span or ragged-row suffix changed.</summary>
    /// <param name="row">The zero-based logical record.</param>
    /// <param name="column">The zero-based rectangular column.</param>
    /// <param name="value">The new decoded field value.</param>
    /// <returns>The complete updated text. This snapshot remains unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The address is outside the table.</exception>
    /// <exception cref="IOException">The new value or expanded table exceeds its limits.</exception>
    internal string Replace(int row, int column, string value)
    {
        CheckAddress(row, column);
        if (value is null || value.Length > MaximumFieldCharacters || value.Contains('\0', StringComparison.Ordinal))
        {
            throw new IOException("Use a bounded text value without binary content.");
        }

        var record = _rows[row];
        if (string.Equals(Get(row, column), value, StringComparison.Ordinal))
        {
            return _text;
        }

        if (column < record.Cells.Length)
        {
            var cell = record.Cells[column];
            return Splice(cell.Start, cell.Length, EncodeCell(value, cell.Quoted));
        }

        var padding = column - record.Cells.Length + 1;
        if (_cellCount + padding > MaximumCells)
        {
            throw new IOException("The expanded table exceeds its cell limit.");
        }

        return Splice(record.End, 0, $"{new string(Delimiter, padding)}{EncodeCell(value, false)}");
    }

    /// <summary>Finds the separator with the broadest record coverage outside quoted fields.</summary>
    /// <param name="text">The complete source.</param>
    /// <returns>The detected separator, defaulting to comma for an ambiguous single-column file.</returns>
    private static char DetectDelimiter(string text)
    {
        var comma = new Probe(',');
        var semicolon = new Probe(';');
        var tab = new Probe('\t');
        Probe[] probes = [comma, semicolon, tab];
        var records = 0;
        var numericCommas = true;
        foreach (var index in OutsideQuotes(text))
        {
            var current = text[index];
            if (IsRecordEnd(text, index))
            {
                FinishProbes(probes);
                records++;
                if (records == DetectionRows)
                {
                    break;
                }
            }
            else
            {
                var probe = current switch { ',' => comma, ';' => semicolon, '\t' => tab, _ => null };
                probe?.Observe();
                if (current == ',' && !IsNumericComma(text, index))
                {
                    numericCommas = false;
                }
            }
        }

        FinishProbes(probes);
        return SelectDelimiter(probes, comma, semicolon, numericCommas);
    }

    /// <summary>Allows decimal commas in a semicolon-separated numeric table.</summary>
    /// <param name="probes">The ordered candidates.</param>
    /// <param name="comma">The comma candidate.</param>
    /// <param name="semicolon">The semicolon candidate.</param>
    /// <param name="numericCommas">Whether every unquoted comma was between digits.</param>
    /// <returns>The selected separator.</returns>
    private static char SelectDelimiter(Probe[] probes, Probe comma, Probe semicolon, bool numericCommas) =>
        semicolon.Total > 0 && comma.Total > 0 && numericCommas && semicolon.CoveredRows >= comma.CoveredRows
            ? semicolon.Delimiter
            : BestProbe(probes).Delimiter;

    /// <summary>Yields only characters outside standard double-quoted field contents.</summary>
    /// <param name="text">The source.</param>
    /// <returns>The unquoted character positions.</returns>
    private static IEnumerable<int> OutsideQuotes(string text)
    {
        var quoted = false;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '"')
            {
                if (quoted && index + 1 < text.Length && text[index + 1] == '"')
                {
                    index++;
                }
                else
                {
                    quoted = !quoted;
                }
            }
            else if (!quoted)
            {
                yield return index;
            }
        }
    }

    /// <summary>Counts paired record terminators once while accepting lone CR and LF.</summary>
    /// <param name="text">The source.</param>
    /// <param name="index">The current unquoted character.</param>
    /// <returns>Whether it ends one logical record.</returns>
    private static bool IsRecordEnd(string text, int index) => text[index] == '\r' || (text[index] == '\n' && (index == 0 || text[index - 1] != '\r'));

    /// <summary>Recognizes decimal-comma candidates in otherwise semicolon-separated data.</summary>
    /// <param name="text">The source.</param>
    /// <param name="index">The comma position.</param>
    /// <returns>Whether digits surround this comma.</returns>
    private static bool IsNumericComma(string text, int index) => index > 0 && index + 1 < text.Length && char.IsDigit(text[index - 1]) && char.IsDigit(text[index + 1]);

    /// <summary>Finishes one logical record for every delimiter candidate.</summary>
    /// <param name="probes">The bounded set of candidates.</param>
    private static void FinishProbes(Probe[] probes)
    {
        foreach (var probe in probes)
        {
            probe.FinishRow();
        }
    }

    /// <summary>Selects coverage first and delimiter frequency second, retaining comma on ties.</summary>
    /// <param name="probes">The ordered candidates.</param>
    /// <returns>The selected candidate.</returns>
    private static Probe BestProbe(Probe[] probes)
    {
        var best = probes[0];
        foreach (var candidate in probes)
        {
            if (candidate.CoveredRows > best.CoveredRows || (candidate.CoveredRows == best.CoveredRows && candidate.Total > best.Total))
            {
                best = candidate;
            }
        }

        return best;
    }

    /// <summary>Quotes only the edited field while retaining its original quoted style.</summary>
    /// <param name="value">The decoded replacement.</param>
    /// <param name="quoted">Whether the original field was quoted.</param>
    /// <returns>The replacement field syntax.</returns>
    /// <exception cref="IOException">The escaped replacement exceeds the raw field limit.</exception>
    private static string EncodeCell(string value, bool quoted)
    {
        var needsQuotes = quoted || value.AsSpan().IndexOfAny(_quotedCharacters) >= 0;
        var text = needsQuotes ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : value;
        if (text.Length > MaximumFieldCharacters)
        {
            throw new IOException("The escaped cell exceeds the field size limit.");
        }

        return text;
    }

    /// <summary>Checks a rectangular view address before exposing any record data.</summary>
    /// <param name="row">The logical record.</param>
    /// <param name="column">The rectangular column.</param>
    /// <exception cref="ArgumentOutOfRangeException">The address is outside the parsed table.</exception>
    private void CheckAddress(int row, int column)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, Rows);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(column, Columns);
    }

    /// <summary>Replaces one exact raw span while leaving the rest of the source untouched.</summary>
    /// <param name="start">The raw span start.</param>
    /// <param name="length">The original raw span length.</param>
    /// <param name="replacement">The new raw field or ragged padding.</param>
    /// <returns>The new complete source.</returns>
    /// <exception cref="IOException">The result exceeds the source size limit.</exception>
    private string Splice(int start, int length, string replacement)
    {
        if (_text.Length - length + replacement.Length > MaximumTextCharacters)
        {
            throw new IOException("The edited table exceeds its text size limit.");
        }

        return string.Concat(_text.AsSpan(0, start), replacement.AsSpan(), _text.AsSpan(start + length));
    }

    /// <summary>One original field span and its decoded value.</summary>
    /// <param name="Start">The original first character.</param>
    /// <param name="Length">The complete original field syntax length.</param>
    /// <param name="Quoted">Whether the original field used quotes.</param>
    /// <param name="Value">The decoded cell text.</param>
    private readonly record struct Cell(int Start, int Length, bool Quoted, string Value);

    /// <summary>One logical record, with its terminator excluded from End.</summary>
    /// <param name="Cells">The actual fields before ragged padding.</param>
    /// <param name="End">The start of the original record terminator, or end of source.</param>
    private readonly record struct Row(Cell[] Cells, int End);

    /// <summary>Collects metadata without reading inside quoted field contents.</summary>
    /// <param name="delimiter">The candidate separator.</param>
    private sealed class Probe(char delimiter)
    {
        /// <summary>The number of candidates in the current record.</summary>
        private int _current;

        /// <summary>Gets the candidate separator.</summary>
        public char Delimiter { get; } = delimiter;

        /// <summary>Gets the number of separators observed.</summary>
        public int Total { get; private set; }

        /// <summary>Gets the logical records containing this separator.</summary>
        public int CoveredRows { get; private set; }

        /// <summary>Counts one unquoted occurrence.</summary>
        public void Observe()
        {
            _current++;
            Total++;
        }

        /// <summary>Retains one record's coverage before starting the next.</summary>
        public void FinishRow()
        {
            if (_current > 0)
            {
                CoveredRows++;
            }

            _current = 0;
        }
    }

    /// <summary>Reads strict field syntax while retaining raw source spans.</summary>
    /// <param name="text">The original source.</param>
    /// <param name="delimiter">The detected separator.</param>
    /// <param name="prefix">The optional text-preamble length.</param>
    private sealed class Parser(string text, char delimiter, int prefix)
    {
        /// <summary>The maximum number of logical records.</summary>
        private const int MaximumRows = 10_000;

        /// <summary>The maximum number of fields in a record.</summary>
        private const int MaximumColumns = 256;

        /// <summary>The next unread character.</summary>
        private int _position = prefix;

        /// <summary>The total fields already parsed.</summary>
        private int _cells;

        /// <summary>Reads logical records without adding a phantom record after a final terminator.</summary>
        /// <returns>The parsed records.</returns>
        /// <exception cref="IOException">The table exceeds its record limit.</exception>
        public Row[] ReadRows()
        {
            var rows = new List<Row>();
            while (_position < text.Length)
            {
                if (rows.Count == MaximumRows)
                {
                    throw new IOException("The table exceeds its 10,000 record limit.");
                }

                rows.Add(ReadRow());
            }

            return [.. rows];
        }

        /// <summary>Reads one record and then consumes its exact original terminator.</summary>
        /// <returns>The fields and their insertion position.</returns>
        /// <exception cref="IOException">The table exceeds a field or total-cell limit.</exception>
        private Row ReadRow()
        {
            var fields = new List<Cell>();
            while (true)
            {
                if (fields.Count == MaximumColumns || _cells == MaximumCells)
                {
                    throw new IOException("The table exceeds its column or total-cell limit.");
                }

                fields.Add(ReadCell());
                _cells++;
                if (_position < text.Length && text[_position] == delimiter)
                {
                    _position++;
                    continue;
                }

                var end = _position;
                SkipTerminator();
                return new([.. fields], end);
            }
        }

        /// <summary>Selects quoted or ordinary field syntax at the next field boundary.</summary>
        /// <returns>The next original field span.</returns>
        private Cell ReadCell() => _position < text.Length && text[_position] == '"' ? ReadQuoted() : ReadPlain();

        /// <summary>Reads an unquoted field without trimming whitespace.</summary>
        /// <returns>The raw span and unchanged field text.</returns>
        /// <exception cref="IOException">A quote appears in unquoted syntax or the field is oversized.</exception>
        private Cell ReadPlain()
        {
            var start = _position;
            while (_position < text.Length && text[_position] != delimiter && text[_position] is not ('\r' or '\n'))
            {
                if (text[_position] == '"' || _position - start == MaximumFieldCharacters)
                {
                    throw new IOException("Quote a field containing quotes and keep each field within 65,536 raw characters.");
                }

                _position++;
            }

            return new(start, _position - start, false, text[start.._position]);
        }

        /// <summary>Reads escaped quotes, embedded delimiters and multiline quoted values.</summary>
        /// <returns>The complete quoted raw span and decoded field.</returns>
        /// <exception cref="IOException">The field is unclosed, oversized or followed by invalid syntax.</exception>
        private Cell ReadQuoted()
        {
            var start = _position;
            _position++;
            var value = new StringBuilder();
            while (_position < text.Length)
            {
                if (_position - start >= MaximumFieldCharacters)
                {
                    throw new IOException("The quoted field exceeds its raw character limit.");
                }

                var current = text[_position];
                _position++;
                if (current != '"')
                {
                    _ = value.Append(current);
                    continue;
                }

                if (_position < text.Length && text[_position] == '"')
                {
                    _ = value.Append('"');
                    _position++;
                    continue;
                }

                CheckAfterQuote();
                return new(start, _position - start, true, value.ToString());
            }

            throw new IOException("The quoted field is not closed.");
        }

        /// <summary>Requires a field or record boundary immediately after closing quotes.</summary>
        /// <exception cref="IOException">Characters follow a closing quote before the next separator.</exception>
        private void CheckAfterQuote()
        {
            if (_position < text.Length && text[_position] != delimiter && text[_position] is not ('\r' or '\n'))
            {
                throw new IOException("A closing quote must be followed by the delimiter, a record terminator or end of file.");
            }
        }

        /// <summary>Consumes CRLF as a pair and retains lone CR or LF as a single terminator.</summary>
        private void SkipTerminator()
        {
            if (_position == text.Length)
            {
                return;
            }

            var current = text[_position];
            _position++;
            if (current == '\r' && _position < text.Length && text[_position] == '\n')
            {
                _position++;
            }
        }
    }
}
