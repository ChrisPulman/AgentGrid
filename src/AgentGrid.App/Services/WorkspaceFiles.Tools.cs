// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.Services;

/// <summary>Provides bounded read-only Git history and parser-validated text formatting.</summary>
internal static partial class WorkspaceFiles
{
    /// <summary>The maximum number of source lines included in a blame request.</summary>
    private const int MaximumBlameLines = 200;

    /// <summary>The maximum retained Git output, measured in UTF-16 characters.</summary>
    private const int MaximumBlameCharacters = 64 * 1024;

    /// <summary>The maximum retained Git error message.</summary>
    private const int MaximumBlameErrorCharacters = 4096;

    /// <summary>The indentation width of a JSON nesting level.</summary>
    private const int JsonIndent = 2;

    /// <summary>The time allowed for a local history lookup.</summary>
    private static readonly TimeSpan _blameDeadline = TimeSpan.FromSeconds(15);

    /// <summary>Reads line attribution for an existing tracked workspace file without invoking text converters.</summary>
    /// <param name="root">The selected local project directory.</param>
    /// <param name="relative">The existing project-relative file.</param>
    /// <param name="token">Stops Git and its output readers.</param>
    /// <returns>At most 200 attributed lines and 64 Ki characters, followed by a limit notice when needed.</returns>
    /// <exception cref="IOException">The file is unsafe, untracked or unavailable in a Git repository.</exception>
    internal static async Task<string> BlameAsync(string root, string relative, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var path = Resolve(root, relative);
        var text = await ReadAsync(root, relative, token).ConfigureAwait(false);
        var lineCount = CountBlameLines(text);
        var start = CreateBlameStart(CheckRoot(root), path, lineCount);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(_blameDeadline);
        try
        {
            ProcessGroup started;
            try
            {
                started = ProcessGroup.Start(start);
            }
            catch (IOException)
            {
                throw new IOException("Git could not be started for this local history lookup.");
            }

            using var group = started;
            var process = group.Process;
            process.StandardInput.Close();
            var output = ReadBlameOutputAsync(process.StandardOutput, MaximumBlameCharacters, deadline.Token);
            var errors = ReadBlameOutputAsync(process.StandardError, MaximumBlameErrorCharacters, deadline.Token);
            try
            {
                await Task.WhenAll(output, errors).ConfigureAwait(false);
                var status = await process.WaitForExitStatusAsync(deadline.Token).ConfigureAwait(false);
                if (status.ExitCode != 0)
                {
                    throw new IOException("Git blame is available for tracked files in an existing repository.");
                }

                var result = await output.ConfigureAwait(false);
                return lineCount > MaximumBlameLines ? $"{result}\nOnly the first 200 lines are shown." : result;
            }
            catch (OperationCanceledException)
            {
                group.Stop();
                throw;
            }
        }
        catch (Win32Exception)
        {
            throw new IOException("Git could not be started for this local history lookup.");
        }
        catch (OperationCanceledException exception) when (!token.IsCancellationRequested)
        {
            throw new IOException("Git blame exceeded the local history time limit.", exception);
        }
    }

    /// <summary>Formats strict JSON or XML markup by changing only insignificant whitespace.</summary>
    /// <param name="relative">The file name used to select a supported formatter.</param>
    /// <param name="text">The bounded editor buffer, never written to disk by this operation.</param>
    /// <returns>The formatted buffer, with string tokens and XML character data preserved.</returns>
    /// <exception cref="IOException">The buffer is oversized, invalid UTF-8 text or malformed JSON.</exception>
    internal static string Format(string relative, string text)
    {
        _ = Encode(text, false);
        var extension = Path.GetExtension(relative).ToUpperInvariant();
        if (extension is ".XML" or ".CSPROJ" or ".PROPS" or ".TARGETS")
        {
            return FormatXmlMarkup(text);
        }

        if (extension != ".JSON")
        {
            throw new IOException("Formatting supports JSON and XML project files (.xml, .csproj, .props, .targets). "
                + "This source language needs a semantic formatter; the editor text has been retained.");
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            var formatted = FormatJsonWhitespace(text);
            _ = Encode(formatted, false);
            return formatted;
        }
        catch (JsonException exception)
        {
            throw new IOException("The JSON is invalid. Correct it before formatting; the editor text has been retained.", exception);
        }
    }

    /// <summary>Configures a literal-path read-only Git command with converters and file-monitor hooks disabled.</summary>
    /// <param name="root">The checked workspace root.</param>
    /// <param name="path">The resolved source path.</param>
    /// <param name="lineCount">The number of source lines.</param>
    /// <returns>The bounded blame command.</returns>
    private static ProcessStartInfo CreateBlameStart(string root, string path, int lineCount)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        GitInteraction.Configure(start);
        string[] range = lineCount == 0 ? [] : ["-L", $"1,{Math.Min(lineCount, MaximumBlameLines).ToString(CultureInfo.InvariantCulture)}"];
        string[] arguments = ["--no-pager", "--literal-pathspecs", "-c", "core.fsmonitor=false", "-c", "color.ui=false",
            "blame", "--no-textconv", "--date=short", .. range, "--", Path.GetRelativePath(root, path)];
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var name in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_COMMON_DIR", "GIT_INDEX_FILE", "GIT_EXTERNAL_DIFF" })
        {
            _ = start.Environment.Remove(name);
        }

        start.Environment["GIT_NO_REPLACE_OBJECTS"] = "1";
        start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        start.Environment["LC_ALL"] = "C";
        return start;
    }

    /// <summary>Counts source lines without treating a final line ending as an extra empty line.</summary>
    /// <param name="text">The source buffer.</param>
    /// <returns>The number of lines.</returns>
    private static int CountBlameLines(string text)
    {
        var lines = 0;
        foreach (var character in text)
        {
            lines += character == '\n' ? 1 : 0;
        }

        return lines + (text.Length > 0 && text[^1] != '\n' ? 1 : 0);
    }

    /// <summary>Drains a redirected stream while retaining only a bounded prefix.</summary>
    /// <param name="reader">The redirected Git stream.</param>
    /// <param name="limit">The maximum retained characters.</param>
    /// <param name="token">Stops reading.</param>
    /// <returns>The prefix and an explicit truncation notice when necessary.</returns>
    private static async Task<string> ReadBlameOutputAsync(StreamReader reader, int limit, CancellationToken token)
    {
        var result = new StringBuilder();
        var buffer = new char[4096];
        var truncated = false;
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) > 0)
        {
            var retained = Math.Min(count, limit - result.Length);
            _ = result.Append(buffer, 0, retained);
            truncated |= retained < count;
        }

        if (truncated)
        {
            _ = result.Append("\nHistory output truncated.");
        }

        return result.ToString();
    }

    /// <summary>Validates XML without DTDs and lays out attributes without changing character data.</summary>
    /// <param name="text">The XML editor buffer.</param>
    /// <returns>XML with each attribute on its own indented line.</returns>
    /// <exception cref="IOException">The XML is malformed or would exceed the editor size limit.</exception>
    private static string FormatXmlMarkup(string text)
    {
        ValidateXml(text);
        var newline = FormattingNewline(text);
        var result = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] != '<')
            {
                _ = result.Append(text[index]);
                continue;
            }

            var suffix = text.AsSpan(index);
            var terminator = XmlTerminator(suffix);
            if (terminator.Length > 0)
            {
                var length = suffix.IndexOf(terminator, StringComparison.Ordinal) + terminator.Length;
                _ = result.Append(text, index, length);
                index += length - 1;
                continue;
            }

            var end = AppendXmlTag(result, text, index, newline);
            index = end;
            if (result.Length > MaximumFileBytes)
            {
                throw new IOException("The formatted XML exceeds the 1 MiB editor limit.");
            }
        }

        var formatted = result.ToString();
        _ = Encode(formatted, false);
        return formatted;
    }

    /// <summary>Changes attribute separators in one validated tag while preserving quoted attribute values.</summary>
    /// <param name="result">The formatted output.</param>
    /// <param name="text">The original XML.</param>
    /// <param name="start">The tag's opening bracket.</param>
    /// <param name="newline">The existing newline convention.</param>
    /// <returns>The closing bracket index.</returns>
    private static int AppendXmlTag(StringBuilder result, string text, int start, string newline)
    {
        for (var index = start; index < text.Length; index++)
        {
            var character = text[index];
            if (character is '\'' or '"')
            {
                var end = text.IndexOf(character, index + 1);
                _ = result.Append(text, index, end - index + 1);
                index = end;
                continue;
            }

            if (char.IsWhiteSpace(character))
            {
                index = AppendXmlGap(result, text, index, newline);
                continue;
            }

            _ = result.Append(character);
            if (character == '>')
            {
                return index;
            }
        }

        return text.Length - 1;
    }

    /// <summary>Rewrites only whitespace separating a tag name or completed attribute from another attribute.</summary>
    /// <param name="result">The output buffer.</param>
    /// <param name="text">The validated XML.</param>
    /// <param name="start">The first whitespace character.</param>
    /// <param name="newline">The original newline convention.</param>
    /// <returns>The last whitespace character consumed.</returns>
    private static int AppendXmlGap(StringBuilder result, string text, int start, string newline)
    {
        var next = start + 1;
        while (char.IsWhiteSpace(text[next]))
        {
            next++;
        }

        if (text[start - 1] != '=' && text[next] is not ('=' or '/' or '>'))
        {
            _ = result.Append(newline).Append("  ");
        }
        else
        {
            _ = result.Append(text, start, next - start);
        }

        return next - 1;
    }

    /// <summary>Recognizes opaque XML sections which must be copied literally.</summary>
    /// <param name="suffix">The XML beginning at an opening bracket.</param>
    /// <returns>The opaque section's terminator, or empty for an element tag.</returns>
    private static string XmlTerminator(ReadOnlySpan<char> suffix)
    {
        if (suffix.StartsWith("<!--", StringComparison.Ordinal))
        {
            return "-->";
        }

        if (suffix.StartsWith("<![CDATA[", StringComparison.Ordinal))
        {
            return "]]>";
        }

        return suffix.StartsWith("<?", StringComparison.Ordinal) ? "?>" : string.Empty;
    }

    /// <summary>Rejects malformed XML and external entity declarations before any buffer rewriting.</summary>
    /// <param name="text">The editor buffer.</param>
    /// <exception cref="IOException">The XML is malformed or includes a DTD.</exception>
    private static void ValidateXml(string text)
    {
        try
        {
            using var source = new StringReader(text);
            using var reader = XmlReader.Create(source, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            while (reader.Read())
            {
                // Validation deliberately never rewrites text, CDATA, comments, or entity spelling.
            }
        }
        catch (XmlException exception)
        {
            throw new IOException("Correct the XML before formatting. DTDs and external entities are not supported; the editor text has been retained.", exception);
        }
    }

    /// <summary>Reindents validated JSON while preserving every string escape and number token exactly.</summary>
    /// <param name="text">Strict JSON already accepted by the parser.</param>
    /// <returns>The whitespace-only rewrite.</returns>
    /// <exception cref="IOException">Indentation would exceed the editable buffer limit.</exception>
    private static string FormatJsonWhitespace(string text)
    {
        var result = new StringBuilder(text.Length);
        var newline = FormattingNewline(text);
        var depth = 0;
        var quoted = false;
        var escaped = false;
        var previous = '\0';
        foreach (var character in text)
        {
            if (quoted)
            {
                _ = result.Append(character);
                quoted = escaped || character != '"';
                escaped = !escaped && character == '\\';
            }
            else if (!char.IsWhiteSpace(character))
            {
                AppendJsonToken(result, character, newline, ref depth, previous);
                quoted = character == '"';
                previous = character;
            }

            if (result.Length > MaximumFileBytes)
            {
                throw new IOException("The formatted JSON exceeds the 1 MiB editor limit.");
            }
        }

        if (text.EndsWith('\n') || text.EndsWith('\r'))
        {
            _ = result.Append(newline);
        }

        return result.ToString();
    }

    /// <summary>Preserves the first supported line-ending convention found in a source buffer.</summary>
    /// <param name="text">The original source.</param>
    /// <returns>CRLF, LF or CR, defaulting to LF when the source has no line ending.</returns>
    private static string FormattingNewline(string text)
    {
        var index = text.AsSpan().IndexOfAny('\r', '\n');
        if (index < 0 || text[index] == '\n')
        {
            return "\n";
        }

        return index + 1 < text.Length && text[index + 1] == '\n' ? "\r\n" : "\r";
    }

    /// <summary>Indents JSON structural tokens without changing their spelling.</summary>
    /// <param name="result">The output buffer.</param>
    /// <param name="character">The current unquoted token.</param>
    /// <param name="newline">The original newline convention.</param>
    /// <param name="depth">The current nesting depth.</param>
    /// <param name="previous">The previous non-whitespace token.</param>
    private static void AppendJsonToken(StringBuilder result, char character, string newline, ref int depth, char previous)
    {
        AppendJsonIndent(result, character, newline, ref depth, previous);
        _ = result.Append(character);
        if (character == ':')
        {
            _ = result.Append(' ');
        }

        depth += character is '{' or '[' ? 1 : 0;
    }

    /// <summary>Adds insignificant indentation before a structural token.</summary>
    /// <param name="result">The output buffer.</param>
    /// <param name="character">The current token.</param>
    /// <param name="newline">The newline convention.</param>
    /// <param name="depth">The active nesting depth.</param>
    /// <param name="previous">The preceding token.</param>
    private static void AppendJsonIndent(StringBuilder result, char character, string newline, ref int depth, char previous)
    {
        if (character is '}' or ']')
        {
            depth--;
            if (previous is not ('{' or '['))
            {
                _ = result.Append(newline).Append(' ', depth * JsonIndent);
            }
        }
        else if (previous is '{' or '[' or ',')
        {
            _ = result.Append(newline).Append(' ', depth * JsonIndent);
        }
    }
}
