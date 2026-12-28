// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AgentGrid.App.Services;

/// <summary>Reads bounded notebook v4 data and patches only explicitly reviewed inert cell results.</summary>
internal sealed class NotebookDocument
{
    /// <summary>The supported notebook major version.</summary>
    private const int NotebookVersion = 4;

    /// <summary>The maximum encoded notebook size.</summary>
    private const int MaximumNotebookBytes = 1024 * 1024;

    /// <summary>The maximum JSON nesting depth.</summary>
    private const int MaximumDepth = 32;

    /// <summary>The maximum cells presented in one notebook.</summary>
    private const int MaximumCells = 1000;

    /// <summary>The maximum source characters held for one cell.</summary>
    private const int MaximumSource = 128_000;

    /// <summary>The maximum inert output characters after making terminal controls visible.</summary>
    private const int MaximumOutput = 512 * 1024;

    /// <summary>The reviewed bridge output budget, including its bounded truncation notice.</summary>
    private const int MaximumReviewedOutput = 128 * 1024;

    /// <summary>The maximum outputs accepted in one code cell.</summary>
    private const int MaximumOutputs = 256;

    /// <summary>The maximum properties inspected on a notebook, cell or output object.</summary>
    private const int MaximumProperties = 256;

    /// <summary>The maximum fragments in a multiline text field.</summary>
    private const int MaximumFragments = 10_000;

    /// <summary>The canonical code-cell type.</summary>
    private const string CodeKind = "code";

    /// <summary>The cell source member.</summary>
    private const string SourceMember = "source";

    /// <summary>The code-cell output member.</summary>
    private const string OutputsMember = "outputs";

    /// <summary>The cell execution counter member.</summary>
    private const string CountMember = "execution_count";

    /// <summary>The output discriminator member.</summary>
    private const string OutputKindMember = "output_type";

    /// <summary>The strict UTF-8 codec used for bounded JSON offsets.</summary>
    private static readonly UTF8Encoding _utf8 = new(false, true);

    /// <summary>The original source text, never modified by a result patch.</summary>
    private readonly string _text;

    /// <summary>The encoded JSON without an optional text preamble.</summary>
    private readonly byte[] _json;

    /// <summary>The optional text preamble length in UTF-16 units.</summary>
    private readonly int _prefix;

    /// <summary>The immutable parsed cell models.</summary>
    private readonly ImmutableArray<NotebookCell> _cells;

    /// <summary>Initializes a new instance of the <see cref="NotebookDocument"/> class.</summary>
    /// <param name="text">The original source text.</param>
    /// <param name="json">The bounded encoded JSON.</param>
    /// <param name="prefix">The optional leading text preamble length.</param>
    /// <param name="cells">The parsed cell previews.</param>
    private NotebookDocument(string text, byte[] json, int prefix, NotebookCell[] cells)
    {
        (_text, _json, _prefix) = (text, json, prefix);
        _cells = cells.ToImmutableArray();
    }

    /// <summary>Gets immutable cell data without exposing patch authority or allocating on access.</summary>
    public ImmutableArray<NotebookCell> Cells => _cells;

    /// <summary>Parses v4 notebook data without rendering rich output or executing source.</summary>
    /// <param name="text">The complete notebook JSON.</param>
    /// <returns>The immutable notebook snapshot.</returns>
    /// <exception cref="IOException">The notebook is malformed, unsupported or exceeds its limits.</exception>
    internal static NotebookDocument Parse(string text)
    {
        try
        {
            RequireSize(text);
            var prefix = text.StartsWith('\uFEFF') ? 1 : 0;
            var json = _utf8.GetBytes(text[prefix..]);
            using var parsed = JsonDocument.Parse(json, new() { MaxDepth = MaximumDepth });
            var root = parsed.RootElement;
            RequireObject(root);
            if (!root.TryGetProperty("nbformat", out var version) || !version.TryGetInt32(out var major) || major != NotebookVersion)
            {
                throw new IOException("Choose a notebook with nbformat major version 4.");
            }

            if (!root.TryGetProperty("cells", out var cells) || cells.ValueKind != JsonValueKind.Array || cells.GetArrayLength() > MaximumCells)
            {
                throw new IOException("The notebook needs a bounded cells array.");
            }

            return new(text, json, prefix, ReadCells(cells));
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new IOException("The notebook contains invalid or unsupported v4 JSON data.", exception);
        }
    }

    /// <summary>Returns JSON with only the chosen code cell's reviewed result and count changed.</summary>
    /// <param name="index">The zero-based code cell.</param>
    /// <param name="output">The reviewed plain text, with control characters made visible.</param>
    /// <param name="count">The nonnegative recorded execution count.</param>
    /// <param name="failed">Whether to record a standard inert error output.</param>
    /// <returns>The updated JSON. This snapshot remains unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The selected cell index is outside the notebook.</exception>
    /// <exception cref="IOException">The cell is not code or the reviewed result exceeds its limits.</exception>
    internal string WithResult(int index, string output, int count, bool failed)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _cells.Length);
        if (_cells[index].Kind != CodeKind || count < 0)
        {
            throw new IOException("Apply a reviewed result only to a code cell with a nonnegative execution count.");
        }

        var inert = InertOutput(output, MaximumReviewedOutput);
        var encoded = ResultJson(inert, failed);
        var location = FindCell(index);
        var patches = ResultPatches(location, encoded, count.ToString(CultureInfo.InvariantCulture));
        patches.Sort(static (left, right) => right.Start.CompareTo(left.Start));
        var updated = _text;
        foreach (var patch in patches)
        {
            updated = string.Concat(updated.AsSpan(0, patch.Start), patch.Text.AsSpan(), updated.AsSpan(patch.Start + patch.Length));
        }

        RequireSize(updated);
        return updated;
    }

    /// <summary>Rejects oversized input before JSON allocation or result publication.</summary>
    /// <param name="text">The complete notebook text.</param>
    /// <exception cref="IOException">The text is absent or exceeds the encoded size limit.</exception>
    private static void RequireSize(string text)
    {
        if (text is null || text.Length > MaximumNotebookBytes || _utf8.GetByteCount(text) > MaximumNotebookBytes)
        {
            throw new IOException("Open or save a notebook of at most 1 MiB.");
        }
    }

    /// <summary>Checks object shape and rejects duplicate structural members.</summary>
    /// <param name="element">A notebook, cell or output object.</param>
    /// <exception cref="IOException">The object is malformed or ambiguous.</exception>
    private static void RequireObject(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new IOException("Notebook cells and output records must be JSON objects.");
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (names.Count == MaximumProperties || !names.Add(property.Name))
            {
                throw new IOException("A notebook object repeats a member or exceeds its property limit.");
            }
        }
    }

    /// <summary>Reads inert cell models while leaving all JSON metadata in the original source.</summary>
    /// <param name="array">The validated cell array.</param>
    /// <returns>The bounded immutable models.</returns>
    /// <exception cref="IOException">A cell type or source is unsupported.</exception>
    private static NotebookCell[] ReadCells(JsonElement array)
    {
        var cells = new List<NotebookCell>();
        foreach (var cell in array.EnumerateArray())
        {
            RequireObject(cell);
            var kind = RequiredString(cell, "cell_type");
            if (kind is not (CodeKind or "markdown" or "raw") || !cell.TryGetProperty(SourceMember, out var source))
            {
                throw new IOException("A v4 cell needs code, markdown or raw type and text source.");
            }

            cells.Add(new(kind, ReadText(source, MaximumSource, string.Empty), kind == CodeKind ? ReadOutputs(cell) : string.Empty, ReadCount(cell, kind)));
        }

        return [.. cells];
    }

    /// <summary>Reads a code cell's optional execution count.</summary>
    /// <param name="cell">The validated cell.</param>
    /// <param name="kind">The cell type.</param>
    /// <returns>The nonnegative count or null.</returns>
    /// <exception cref="IOException">The count is neither null nor a nonnegative integer.</exception>
    private static int? ReadCount(JsonElement cell, string kind)
    {
        if (kind != CodeKind || !cell.TryGetProperty(CountMember, out var count) || count.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var number) && number >= 0
            ? number
            : throw new IOException("A code-cell execution count must be null or a nonnegative integer.");
    }

    /// <summary>Extracts only inert text from existing outputs, omitting every active or rich MIME representation.</summary>
    /// <param name="cell">The validated code cell.</param>
    /// <returns>The bounded plain preview.</returns>
    /// <exception cref="IOException">An output array or combined preview exceeds its limits.</exception>
    private static string ReadOutputs(JsonElement cell)
    {
        if (!cell.TryGetProperty(OutputsMember, out var outputs))
        {
            return string.Empty;
        }

        if (outputs.ValueKind != JsonValueKind.Array || outputs.GetArrayLength() > MaximumOutputs)
        {
            throw new IOException("A code cell needs a bounded output array.");
        }

        var text = new StringBuilder();
        foreach (var output in outputs.EnumerateArray())
        {
            RequireObject(output);
            var part = ReadOutput(output);
            if (text.Length + part.Length > MaximumOutput)
            {
                throw new IOException("The cell output exceeds its inert text preview limit.");
            }

            _ = text.Append(part);
        }

        return InertOutput(text.ToString(), MaximumOutput);
    }

    /// <summary>Chooses plain text only from a standard output record.</summary>
    /// <param name="output">The existing output object.</param>
    /// <returns>The unrendered text or an omission marker.</returns>
    private static string ReadOutput(JsonElement output)
    {
        var kind = RequiredString(output, OutputKindMember);
        return kind switch
        {
            "stream" => output.TryGetProperty("text", out var text) ? ReadText(text, MaximumOutput, string.Empty) : string.Empty,
            "display_data" or "execute_result" => ReadMime(output),
            "error" => ReadError(output),
            _ => "[Non-text output omitted]",
        };
    }

    /// <summary>Ignores HTML, JavaScript, image and widget MIME data.</summary>
    /// <param name="output">The existing output record.</param>
    /// <returns>The inert text/plain representation or an omission marker.</returns>
    private static string ReadMime(JsonElement output) => output.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
        && data.TryGetProperty("text/plain", out var plain) ? ReadText(plain, MaximumOutput, string.Empty) : "[Non-text output omitted]";

    /// <summary>Reads a traceback as ordinary text or falls back to its error value.</summary>
    /// <param name="output">The existing error record.</param>
    /// <returns>The bounded unrendered error text.</returns>
    private static string ReadError(JsonElement output)
    {
        if (output.TryGetProperty("traceback", out var trace) && trace.ValueKind == JsonValueKind.Array && trace.GetArrayLength() > 0)
        {
            return ReadText(trace, MaximumOutput, "\n");
        }

        return output.TryGetProperty("evalue", out var value) ? ReadText(value, MaximumOutput, string.Empty) : string.Empty;
    }

    /// <summary>Reads the notebook multiline-string representation without interpreting it.</summary>
    /// <param name="value">A string or an array of string fragments.</param>
    /// <param name="maximum">The maximum joined characters.</param>
    /// <param name="separator">The separator for traceback fragments, or empty for source lines.</param>
    /// <returns>The bounded joined text.</returns>
    /// <exception cref="IOException">A value is non-text or exceeds its limits.</exception>
    private static string ReadText(JsonElement value, int maximum, string separator)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            var direct = value.GetString() ?? string.Empty;
            return direct.Length <= maximum ? direct : throw new IOException("A notebook text value exceeds its character limit.");
        }

        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > MaximumFragments)
        {
            throw new IOException("Notebook text must be a bounded string or array of strings.");
        }

        var text = new StringBuilder();
        var first = true;
        foreach (var fragment in value.EnumerateArray())
        {
            AppendFragment(text, ReadFragment(fragment), first ? string.Empty : separator, maximum);
            first = false;
        }

        return text.ToString();
    }

    /// <summary>Requires a multiline fragment to remain ordinary text.</summary>
    /// <param name="fragment">One JSON array value.</param>
    /// <returns>The unmodified fragment.</returns>
    /// <exception cref="IOException">The fragment is not a string.</exception>
    private static string ReadFragment(JsonElement fragment) => fragment.ValueKind == JsonValueKind.String
        ? fragment.GetString() ?? string.Empty
        : throw new IOException("Every notebook text fragment must be a string.");

    /// <summary>Appends one bounded source or output fragment.</summary>
    /// <param name="target">The joined preview.</param>
    /// <param name="part">The next string fragment.</param>
    /// <param name="separator">The exact separator preceding this fragment.</param>
    /// <param name="maximum">The joined character budget.</param>
    /// <exception cref="IOException">The text array exceeds its budget.</exception>
    private static void AppendFragment(StringBuilder target, string part, string separator, int maximum)
    {
        if (target.Length + separator.Length + part.Length > maximum)
        {
            throw new IOException("A notebook text array exceeds its character limit.");
        }

        _ = target.Append(separator).Append(part);
    }

    /// <summary>Reads a structural string without inferring executable behavior from metadata.</summary>
    /// <param name="element">The validated object.</param>
    /// <param name="name">The required member.</param>
    /// <returns>The member text.</returns>
    /// <exception cref="IOException">The structural member is missing or non-text.</exception>
    private static string RequiredString(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
        ? value.GetString() ?? string.Empty
        : throw new IOException("A notebook structural member is missing or is not text.");

    /// <summary>Makes terminal controls visible and bounds the saved or displayed plain text.</summary>
    /// <param name="output">The reviewed text.</param>
    /// <param name="maximumInput">The raw text limit before escaping controls.</param>
    /// <returns>Text that cannot act as terminal control sequences.</returns>
    /// <exception cref="IOException">The reviewed or expanded inert text exceeds its limit.</exception>
    private static string InertOutput(string output, int maximumInput)
    {
        if (output is null || output.Length > maximumInput)
        {
            throw new IOException("The notebook output exceeds its bounded review limit.");
        }

        RequireOutputEncoding(output);
        var result = new StringBuilder();
        foreach (var character in output)
        {
            if (char.IsControl(character) && character is not ('\r' or '\n' or '\t'))
            {
                _ = result.Append("\\u").Append(((int)character).ToString("X4", CultureInfo.InvariantCulture));
            }
            else
            {
                _ = result.Append(character);
            }

            if (result.Length > MaximumOutput)
            {
                throw new IOException("The visible inert notebook output exceeds its character limit.");
            }
        }

        return result.ToString();
    }

    /// <summary>Rejects malformed UTF-16 instead of silently changing the reviewed output.</summary>
    /// <param name="output">The bounded text being reviewed or displayed.</param>
    /// <exception cref="IOException">The text contains an unpaired surrogate.</exception>
    private static void RequireOutputEncoding(string output)
    {
        try
        {
            _ = _utf8.GetByteCount(output);
        }
        catch (EncoderFallbackException exception)
        {
            throw new IOException("Notebook output must contain valid Unicode text.", exception);
        }
    }

    /// <summary>Creates standard notebook output with no rich MIME data, HTML or JavaScript objects.</summary>
    /// <param name="output">The reviewed inert text.</param>
    /// <param name="failed">Whether to record an error output.</param>
    /// <returns>The complete output-array JSON.</returns>
    private static string ResultJson(string output, bool failed)
    {
        using var data = new MemoryStream();
        using (var writer = new Utf8JsonWriter(data))
        {
            writer.WriteStartArray();
            writer.WriteStartObject();
            writer.WriteString(OutputKindMember, failed ? "error" : "stream");
            if (failed)
            {
                writer.WriteString("ename", "ExecutionError");
                writer.WriteString("evalue", output);
                writer.WriteStartArray("traceback");
                writer.WriteEndArray();
            }
            else
            {
                writer.WriteString("name", "stdout");
                writer.WriteString("text", output);
            }

            writer.WriteEndObject();
            writer.WriteEndArray();
        }

        return _utf8.GetString(data.ToArray());
    }

    /// <summary>Locates one bounded logical array position.</summary>
    /// <param name="reader">The reader positioned at the validated cells array.</param>
    /// <param name="selected">The chosen cell index.</param>
    /// <returns>The cell's original value spans.</returns>
    /// <exception cref="IOException">The cell array ended unexpectedly.</exception>
    private static CellLocation FindArrayCell(ref Utf8JsonReader reader, int selected)
    {
        var index = 0;
        while (reader.Read())
        {
            if (index == selected)
            {
                return FindCellMembers(ref reader);
            }

            reader.Skip();
            index++;
        }

        throw new IOException("The reviewed notebook cell is no longer available.");
    }

    /// <summary>Records byte offsets only for outputs and execution_count in the chosen cell.</summary>
    /// <param name="reader">The reader at the selected cell object.</param>
    /// <returns>The exact original field value spans and closing-brace position.</returns>
    /// <exception cref="IOException">The selected cell is incomplete.</exception>
    private static CellLocation FindCellMembers(ref Utf8JsonReader reader)
    {
        ValueSpan? outputs = null;
        ValueSpan? count = null;
        var depth = reader.CurrentDepth;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject && reader.CurrentDepth == depth)
            {
                return new(outputs, count, checked((int)reader.TokenStartIndex));
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new IOException("The reviewed notebook cell is incomplete.");
            }

            var name = reader.GetString();
            _ = reader.Read();
            var start = checked((int)reader.TokenStartIndex);
            reader.Skip();
            var span = new ValueSpan(start, checked((int)reader.BytesConsumed) - start);
            if (name == OutputsMember)
            {
                outputs = span;
            }
            else if (name == CountMember)
            {
                count = span;
            }
        }

        throw new IOException("The reviewed notebook cell is incomplete.");
    }

    /// <summary>Finds only the selected root cells-array element, never metadata with similar names.</summary>
    /// <param name="selected">The reviewed cell index.</param>
    /// <returns>The selected cell's original value spans.</returns>
    /// <exception cref="IOException">The immutable parsed cell could not be located.</exception>
    private CellLocation FindCell(int selected)
    {
        var reader = new Utf8JsonReader(_json, new JsonReaderOptions { MaxDepth = MaximumDepth });
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1 || !reader.ValueTextEquals("cells"))
            {
                continue;
            }

            _ = reader.Read();
            return FindArrayCell(ref reader, selected);
        }

        throw new IOException("The reviewed notebook cell is no longer available.");
    }

    /// <summary>Builds replacements for known values and appends only missing standard result members.</summary>
    /// <param name="location">The original cell spans.</param>
    /// <param name="output">The serialized output array.</param>
    /// <param name="count">The serialized integer count.</param>
    /// <returns>The bounded set of raw-text patches.</returns>
    private List<TextPatch> ResultPatches(CellLocation location, string output, string count)
    {
        var patches = new List<TextPatch>();
        var appended = new StringBuilder();
        AddResultPatch(location.Outputs, output, OutputsMember, patches, appended);
        AddResultPatch(location.Count, count, CountMember, patches, appended);
        if (appended.Length > 0)
        {
            patches.Add(Patch(new(location.End, 0), appended.ToString()));
        }

        return patches;
    }

    /// <summary>Replaces a known original JSON value or appends a missing result property.</summary>
    /// <param name="span">The existing value span.</param>
    /// <param name="value">The newly serialized JSON value.</param>
    /// <param name="name">The standard ASCII property name.</param>
    /// <param name="patches">The collected span replacements.</param>
    /// <param name="appended">The missing-member suffix.</param>
    private void AddResultPatch(ValueSpan? span, string value, string name, List<TextPatch> patches, StringBuilder appended)
    {
        if (span is { } existing)
        {
            patches.Add(Patch(existing, value));
        }
        else
        {
            _ = appended.Append(",\"").Append(name).Append("\":").Append(value);
        }
    }

    /// <summary>Maps UTF-8 JSON reader positions back to exact UTF-16 source spans.</summary>
    /// <param name="span">The original encoded span.</param>
    /// <param name="text">The replacement JSON.</param>
    /// <returns>The original text position and replacement.</returns>
    private TextPatch Patch(ValueSpan span, string text) => new(_prefix + _utf8.GetCharCount(_json.AsSpan(0, span.Start)), _utf8.GetCharCount(_json.AsSpan(span.Start, span.Length)), text);

    /// <summary>One original encoded JSON value span.</summary>
    /// <param name="Start">The UTF-8 byte start.</param>
    /// <param name="Length">The UTF-8 byte length.</param>
    private readonly record struct ValueSpan(int Start, int Length);

    /// <summary>One selected code cell's result positions.</summary>
    /// <param name="Outputs">The optional original output-array span.</param>
    /// <param name="Count">The optional original execution-count span.</param>
    /// <param name="End">The UTF-8 byte position of its closing brace.</param>
    private readonly record struct CellLocation(ValueSpan? Outputs, ValueSpan? Count, int End);

    /// <summary>One exact source-text replacement.</summary>
    /// <param name="Start">The UTF-16 source start.</param>
    /// <param name="Length">The original UTF-16 length.</param>
    /// <param name="Text">The replacement JSON text.</param>
    private readonly record struct TextPatch(int Start, int Length, string Text);
}
