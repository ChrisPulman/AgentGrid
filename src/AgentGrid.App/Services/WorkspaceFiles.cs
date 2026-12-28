// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.App.Plugins;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services;

/// <summary>Finds and edits bounded existing text files inside one explicitly selected local project.</summary>
internal static partial class WorkspaceFiles
{
    /// <summary>The largest editable file, including its optional UTF-8 preamble.</summary>
    private const int MaximumFileBytes = 1024 * 1024;

    /// <summary>The maximum number of matching paths returned.</summary>
    private const int MaximumResults = 200;

    /// <summary>The maximum directory entries examined by one discovery request.</summary>
    private const int MaximumEntries = 10_000;

    /// <summary>The maximum directory depth below the chosen root.</summary>
    private const int MaximumDepth = 16;

    /// <summary>The maximum path-query length.</summary>
    private const int MaximumQueryLength = 256;

    /// <summary>The maximum portable relative path length.</summary>
    private const int MaximumPathLength = 1024;

    /// <summary>UTF-8 without an encoding preamble.</summary>
    private const string Utf8Name = "UTF-8";

    /// <summary>UTF-8 with its encoding preamble.</summary>
    private const string Utf8BomName = "UTF-8 BOM";

    /// <summary>Little-endian UTF-16 with its encoding preamble.</summary>
    private const string Utf16LittleName = "UTF-16 LE";

    /// <summary>Big-endian UTF-16 with its encoding preamble.</summary>
    private const string Utf16BigName = "UTF-16 BE";

    /// <summary>The choice that retains supplied line terminators.</summary>
    private const string PreserveEndings = "Preserve";

    /// <summary>The line-feed ending label.</summary>
    private const string LineFeedName = "LF";

    /// <summary>The paired carriage-return and line-feed ending label.</summary>
    private const string ReturnFeedName = "CRLF";

    /// <summary>The carriage-return ending label.</summary>
    private const string CarriageReturnName = "CR";

    /// <summary>The flag identifying a paired line terminator.</summary>
    private const int PairedReturnFlag = 1;

    /// <summary>The flag identifying a lone line feed.</summary>
    private const int LineFeedFlag = 2;

    /// <summary>The flag identifying a lone carriage return.</summary>
    private const int CarriageReturnFlag = 4;

    /// <summary>Serializes editor saves so two panes cannot overwrite each other's reviewed version.</summary>
    private static readonly SemaphoreSlim _saving = new(1, 1);

    /// <summary>Rejects invalid UTF-8 rather than silently rewriting source text.</summary>
    private static readonly UTF8Encoding _utf8 = new(false, true);

    /// <summary>The optional UTF-8 byte order mark.</summary>
    private static readonly byte[] _preamble = Encoding.UTF8.GetPreamble();

    /// <summary>The strict little-endian UTF-16 codec.</summary>
    private static readonly UnicodeEncoding _utf16Little = new(false, true, true);

    /// <summary>The strict big-endian UTF-16 codec.</summary>
    private static readonly UnicodeEncoding _utf16Big = new(true, true, true);

    /// <summary>The little-endian UTF-16 encoding marker.</summary>
    private static readonly byte[] _littlePreamble = _utf16Little.GetPreamble();

    /// <summary>The big-endian UTF-16 encoding marker.</summary>
    private static readonly byte[] _bigPreamble = _utf16Big.GetPreamble();

    /// <summary>Safe hidden files commonly edited with source code.</summary>
    private static readonly HashSet<string> _dotFiles = [with(StringComparer.OrdinalIgnoreCase), ".gitignore", ".gitattributes", ".editorconfig", ".dockerignore", ".npmignore", ".prettierignore"];

    /// <summary>Source and configuration formats accepted for strict UTF-8 editing.</summary>
    private static readonly HashSet<string> _extensions =
    [
        with(StringComparer.OrdinalIgnoreCase),
        ".cs", ".csproj", ".sln", ".slnx", ".props", ".targets", ".razor", ".axaml", ".xaml", ".resx", ".nuspec",
        ".json", ".ipynb", ".yaml", ".yml", ".toml", ".xml", ".config", ".ini", ".conf", ".properties", ".md", ".markdown", ".mmd", ".mermaid", ".txt", ".csv", ".tsv",
        ".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".css", ".scss", ".html", ".htm", ".svg", ".vue", ".svelte",
        ".sh", ".ps1", ".bat", ".cmd", ".py", ".rb", ".go", ".rs", ".c", ".h", ".hpp", ".cpp", ".java",
        ".kt", ".kts", ".swift", ".sql", ".proto", ".graphql", ".gql", ".http", ".rest", ".fs", ".fsx", ".vb",
        ".gradle", ".lock", ".diff", ".patch",
    ];

    /// <summary>Searches relative paths without opening file contents during discovery.</summary>
    /// <param name="root">The absolute selected project directory.</param>
    /// <param name="query">A case-insensitive relative path fragment, or empty to list files.</param>
    /// <param name="token">Stops traversal.</param>
    /// <returns>At most two hundred normalized relative paths.</returns>
    /// <exception cref="IOException">The root or query is unsafe, missing or inaccessible.</exception>
    internal static async Task<string[]> SearchAsync(string root, string query, CancellationToken token)
    {
        try
        {
            if (query is null || query.Length > MaximumQueryLength)
            {
                throw new IOException("Use a path search of at most 256 characters.");
            }

            return await Task.Run(() => Search(CheckRoot(root), query, token), token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new IOException("The selected workspace could not be searched safely.", exception);
        }
    }

    /// <summary>Reads one existing regular UTF-8 project file, omitting its byte order mark.</summary>
    /// <param name="root">The selected project directory.</param>
    /// <param name="relative">The relative project file.</param>
    /// <param name="token">Stops reading.</param>
    /// <returns>The editable text.</returns>
    /// <exception cref="IOException">The file is missing, binary, linked, hidden or outside the project.</exception>
    internal static async Task<string> ReadAsync(string root, string relative, CancellationToken token)
    {
        try
        {
            var path = Resolve(root, relative);
            return Decode(await ReadBytesAsync(path, token).ConfigureAwait(false));
        }
        catch (Exception exception) when (exception is ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new IOException("Choose an existing regular UTF-8 file inside the selected project.", exception);
        }
    }

    /// <summary>Opens a strict UTF document with immutable byte-aware concurrency metadata.</summary>
    /// <param name="root">The selected project root.</param>
    /// <param name="relative">The existing relative file name.</param>
    /// <param name="token">Stops opening the document.</param>
    /// <returns>The decoded document, detected encoding and line-ending metadata.</returns>
    /// <exception cref="IOException">The path, encoding or text content is unsuitable for editing.</exception>
    internal static async Task<WorkspaceDocument> OpenAsync(string root, string relative, CancellationToken token)
    {
        try
        {
            var fullRoot = CheckRoot(root);
            var path = Resolve(fullRoot, relative);
            var content = await ReadBytesAsync(path, token).ConfigureAwait(false);
            return Document(fullRoot, path, content);
        }
        catch (Exception exception) when (exception is ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new IOException("Choose a valid UTF-8 or BOM-marked UTF-16 document inside the project.", exception);
        }
    }

    /// <summary>Writes a reviewed byte version with explicit encoding and line-ending choices.</summary>
    /// <param name="root">The selected project root.</param>
    /// <param name="relative">The existing relative target.</param>
    /// <param name="original">The path-bound document originally opened by the editor.</param>
    /// <param name="text">The edited text.</param>
    /// <param name="format">The supported UTF encoding and Preserve, LF, CRLF or CR ending choice.</param>
    /// <param name="authorized">Checks active host and project write authority.</param>
    /// <param name="token">Stops preparation before publication.</param>
    /// <returns>The saved document and its new byte snapshot.</returns>
    /// <exception cref="IOException">The original bytes changed, authorization ended or the format is unsuitable.</exception>
    internal static async Task<WorkspaceDocument> WriteAsync(
        string root,
        string relative,
        WorkspaceDocument original,
        string text,
        (string Encoding, string Endings) format,
        Func<bool> authorized,
        CancellationToken token)
    {
        await _saving.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (original is null || text is null || authorized is null)
            {
                throw new IOException("Save an opened document with current write authorization.");
            }

            return await WithLockRetryAsync(() => WriteDocumentAsync(root, relative, original, text, format, authorized, token), token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is ArgumentException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            throw new IOException("The document could not be saved safely. The editor text has been retained.", exception);
        }
        finally
        {
            _ = _saving.Release();
        }
    }

    /// <summary>Retries a brief sharing violation, rechecking permissions and the original snapshot on every attempt.</summary>
    /// <param name="operation">The complete document operation.</param>
    /// <param name="token">Stops the wait.</param>
    /// <returns>The validated document.</returns>
    internal static async Task<WorkspaceDocument> WithLockRetryAsync(Func<Task<WorkspaceDocument>> operation, CancellationToken token)
    {
        const int sharingViolation = unchecked((int)0x80070020);
        const int linuxWouldBlock = 11;
        const int macWouldBlock = 35;
        const int retries = 4;
        const int delay = 50;
        var wouldBlock = OperatingSystem.IsMacOS() ? macWouldBlock : linuxWouldBlock;
        var lockError = OperatingSystem.IsWindows() ? sharingViolation : wouldBlock;
        var attempt = 0;
        while (true)
        {
            try
            {
                return await operation().ConfigureAwait(false);
            }
            catch (IOException error) when (error.HResult == lockError && attempt < retries)
            {
                attempt++;
                await Task.Delay(delay, token).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Checks the current file attribute without changing the file.</summary>
    /// <param name="root">The selected local root.</param>
    /// <param name="relative">The project-relative path.</param>
    /// <returns>Whether the file allows edits.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool CanWrite(string root, string relative) => (File.GetAttributes(Resolve(root, relative)) & FileAttributes.ReadOnly) == 0;

    /// <summary>Replaces one existing project file only while its reviewed text remains current.</summary>
    /// <param name="root">The selected project directory.</param>
    /// <param name="relative">The relative project file.</param>
    /// <param name="original">The text originally read by the editor.</param>
    /// <param name="text">The new UTF-8 text.</param>
    /// <param name="token">Stops preparation before the replacement is committed.</param>
    /// <param name="authorized">Checks the current host policy.</param>
    /// <returns>The save operation.</returns>
    /// <exception cref="IOException">The path is unsafe, the file changed, or the new text exceeds its limit.</exception>
    internal static async Task SaveAsync(string root, string relative, string original, string text, CancellationToken token, Func<bool>? authorized = null)
    {
        await _saving.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await SaveCoreAsync(root, relative, original, text, authorized, token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new IOException("The workspace file could not be saved safely. The editor text has been retained.", exception);
        }
        finally
        {
            _ = _saving.Release();
        }
    }

    /// <summary>Checks the opened byte version before normalizing and preparing a replacement.</summary>
    /// <param name="root">The selected project root.</param>
    /// <param name="relative">The existing relative target.</param>
    /// <param name="original">The opened immutable snapshot.</param>
    /// <param name="text">The edited text.</param>
    /// <param name="format">The selected UTF encoding and line-ending policy.</param>
    /// <param name="authorized">Checks current write authority.</param>
    /// <param name="token">Stops preparation.</param>
    /// <returns>The saved snapshot.</returns>
    /// <exception cref="IOException">The original snapshot is stale or belongs to a different path.</exception>
    private static async Task<WorkspaceDocument> WriteDocumentAsync(
        string root,
        string relative,
        WorkspaceDocument original,
        string text,
        (string Encoding, string Endings) format,
        Func<bool> authorized,
        CancellationToken token)
    {
        var fullRoot = CheckRoot(root);
        var path = Resolve(fullRoot, relative);
        RequireWrite(path, authorized);
        var before = await ReadBytesAsync(path, token).ConfigureAwait(false);
        var name = RelativeDocumentPath(fullRoot, path);
        if (!original.Matches(fullRoot, name, before))
        {
            throw new IOException("The document bytes changed or belong to another file. Reload before saving. The editor text has been retained.");
        }

        var content = EncodeDocument(NormalizeEndings(text, format.Endings), format.Encoding);
        if (before.AsSpan().SequenceEqual(content))
        {
            RequireWrite(Resolve(fullRoot, relative), authorized);
            var current = await ReadBytesAsync(path, token).ConfigureAwait(false);
            RequireSameBytes(before, current);
            return Document(fullRoot, path, current);
        }

        await ReplaceDocumentAsync(fullRoot, relative, before, content, authorized, token).ConfigureAwait(false);
        return Document(fullRoot, path, content);
    }

    /// <summary>Atomically publishes prepared document bytes after checking policy and the latest file version.</summary>
    /// <param name="root">The selected project root.</param>
    /// <param name="relative">The relative target.</param>
    /// <param name="before">The opened bytes.</param>
    /// <param name="content">The prepared replacement.</param>
    /// <param name="authorized">Checks current write authority.</param>
    /// <param name="token">Stops preparation before commit.</param>
    /// <returns>The replacement operation.</returns>
    private static async Task ReplaceDocumentAsync(string root, string relative, byte[] before, byte[] content, Func<bool> authorized, CancellationToken token)
    {
        var path = Resolve(root, relative);
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".agentgrid-edit-{Guid.NewGuid():N}.tmp");
        try
        {
            await WriteTemporaryAsync(temporary, path, content, token).ConfigureAwait(false);
            var origin = await PrepareOriginAsync(root, path, temporary, token).ConfigureAwait(false);
            var currentPath = Resolve(root, relative);
            RequireSameBytes(before, await ReadBytesAsync(currentPath, token).ConfigureAwait(false));
            token.ThrowIfCancellationRequested();
            RequireWrite(Resolve(root, relative), authorized);
            File.Replace(temporary, currentPath, null);
            await PublishOriginAsync(origin).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Rejects even a byte-only change made by another editor.</summary>
    /// <param name="original">The expected version.</param>
    /// <param name="current">The current file bytes.</param>
    /// <exception cref="IOException">The file no longer contains the expected byte version.</exception>
    private static void RequireSameBytes(byte[] original, byte[] current)
    {
        if (!original.AsSpan().SequenceEqual(current))
        {
            throw new IOException("The document bytes changed while the save was prepared. Reload before saving.");
        }
    }

    /// <summary>Builds metadata from complete strict UTF bytes.</summary>
    /// <param name="root">The canonical project root.</param>
    /// <param name="path">The canonical full file path.</param>
    /// <param name="content">The complete file bytes.</param>
    /// <returns>The immutable document snapshot.</returns>
    /// <exception cref="IOException">The text contains binary data.</exception>
    private static WorkspaceDocument Document(string root, string path, byte[] content)
    {
        var name = DetectDocumentEncoding(content);
        var codec = DocumentCodec(name);
        var offset = DocumentPreamble(name).Length;
        var text = codec.GetString(content, offset, content.Length - offset);
        if (text.Contains('\0', StringComparison.Ordinal))
        {
            throw new IOException("Binary content cannot be opened in the text editor.");
        }

        return new(root, RelativeDocumentPath(root, path), content, text, name, DescribeEndings(text));
    }

    /// <summary>Recognizes supported BOM markers and otherwise requires strict UTF-8.</summary>
    /// <param name="content">The complete file bytes.</param>
    /// <returns>The encoding label.</returns>
    private static string DetectDocumentEncoding(byte[] content)
    {
        if (content.AsSpan().StartsWith(_preamble))
        {
            return Utf8BomName;
        }

        if (content.AsSpan().StartsWith(_littlePreamble))
        {
            return Utf16LittleName;
        }

        return content.AsSpan().StartsWith(_bigPreamble) ? Utf16BigName : Utf8Name;
    }

    /// <summary>Chooses a strict supported encoder or decoder.</summary>
    /// <param name="encoding">The exact UI encoding label.</param>
    /// <returns>The selected UTF codec.</returns>
    /// <exception cref="IOException">The encoding label is unsupported.</exception>
    private static Encoding DocumentCodec(string encoding) => encoding switch
    {
        Utf8Name or Utf8BomName => _utf8,
        Utf16LittleName => _utf16Little,
        Utf16BigName => _utf16Big,
        _ => throw new IOException("Choose UTF-8, UTF-8 BOM, UTF-16 LE or UTF-16 BE."),
    };

    /// <summary>Retains an explicit preamble choice independently from character encoding.</summary>
    /// <param name="encoding">The selected encoding.</param>
    /// <returns>The bytes written before the encoded text.</returns>
    private static byte[] DocumentPreamble(string encoding) => encoding switch
    {
        Utf8BomName => _preamble,
        Utf16LittleName => _littlePreamble,
        Utf16BigName => _bigPreamble,
        _ => [],
    };

    /// <summary>Encodes a complete bounded UTF document, including its chosen preamble.</summary>
    /// <param name="text">The normalized text.</param>
    /// <param name="encoding">The exact selected encoding label.</param>
    /// <returns>The complete replacement bytes.</returns>
    /// <exception cref="IOException">The text is binary, unsupported or exceeds its byte limit.</exception>
    private static byte[] EncodeDocument(string text, string encoding)
    {
        var codec = DocumentCodec(encoding);
        var preamble = DocumentPreamble(encoding);
        if (text.Contains('\0', StringComparison.Ordinal) || codec.GetByteCount(text) > MaximumFileBytes - preamble.Length)
        {
            throw new IOException("Save at most 1 MiB of text, including its encoding preamble, without binary content.");
        }

        return [.. preamble, .. codec.GetBytes(text)];
    }

    /// <summary>Normalizes all recognized line terminators only when an explicit ending is selected.</summary>
    /// <param name="text">The exact editor text.</param>
    /// <param name="endings">Preserve, LF, CRLF or CR.</param>
    /// <returns>The editor text with the requested line terminators.</returns>
    /// <exception cref="IOException">The line-ending label is unsupported.</exception>
    private static string NormalizeEndings(string text, string endings)
    {
        if (endings == PreserveEndings)
        {
            return text;
        }

        var separator = endings switch
        {
            LineFeedName => "\n",
            ReturnFeedName => "\r\n",
            CarriageReturnName => "\r",
            _ => throw new IOException("Choose Preserve, LF, CRLF or CR line endings."),
        };
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\n", separator, StringComparison.Ordinal);
    }

    /// <summary>Reports uniform, absent or mixed line terminators without modifying text.</summary>
    /// <param name="text">The decoded editor text.</param>
    /// <returns>LF, CRLF, CR, Mixed or None.</returns>
    private static string DescribeEndings(string text) => EndingFlags(text) switch
    {
        0 => "None",
        PairedReturnFlag => ReturnFeedName,
        LineFeedFlag => LineFeedName,
        CarriageReturnFlag => CarriageReturnName,
        _ => "Mixed",
    };

    /// <summary>Identifies every existing terminator while treating CRLF as one sequence.</summary>
    /// <param name="text">The decoded text.</param>
    /// <returns>The flags of terminators present in the document.</returns>
    private static int EndingFlags(string text)
    {
        var flags = 0;
        for (var index = 0; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '\n':
                    {
                        flags |= LineFeedFlag;
                        break;
                    }

                case '\r':
                    {
                        if (index + 1 < text.Length && text[index + 1] == '\n')
                        {
                            flags |= PairedReturnFlag;
                            index++;
                        }
                        else
                        {
                            flags |= CarriageReturnFlag;
                        }

                        break;
                    }
            }
        }

        return flags;
    }

    /// <summary>Normalizes the path stored in a document snapshot.</summary>
    /// <param name="root">The canonical project root.</param>
    /// <param name="path">The resolved full file path.</param>
    /// <returns>The portable relative path.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string RelativeDocumentPath(string root, string path) => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');

    /// <summary>Finds eligible paths within explicit traversal and result limits.</summary>
    /// <param name="root">The validated project root.</param>
    /// <param name="query">The path fragment.</param>
    /// <param name="token">Stops traversal.</param>
    /// <returns>The matching relative paths.</returns>
    private static string[] Search(string root, string query, CancellationToken token)
    {
        var matches = new List<string>();
        var pending = new Queue<(string Folder, int Depth)>();
        pending.Enqueue((root, 0));
        var examined = 0;
        while (pending.TryDequeue(out var directory))
        {
            token.ThrowIfCancellationRequested();
            CheckAncestors(directory.Folder);
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory.Folder))
            {
                token.ThrowIfCancellationRequested();
                examined++;
                if (examined > MaximumEntries || matches.Count == MaximumResults)
                {
                    return Sorted(matches);
                }

                AddCandidate(root, entry, directory.Depth, query, pending, matches);
            }
        }

        return Sorted(matches);
    }

    /// <summary>Inspects only path metadata and skips hidden, linked or generated content.</summary>
    /// <param name="root">The project root.</param>
    /// <param name="entry">The enumerated path.</param>
    /// <param name="depth">The containing directory depth.</param>
    /// <param name="query">The path query.</param>
    /// <param name="pending">The bounded discovery queue.</param>
    /// <param name="matches">The matching relative paths.</param>
    private static void AddCandidate(string root, string entry, int depth, string query, Queue<(string Folder, int Depth)> pending, List<string> matches)
    {
        var attributes = File.GetAttributes(entry);
        var directory = (attributes & FileAttributes.Directory) != 0;
        if (!AllowedComponent(Path.GetFileName(entry), directory, attributes))
        {
            return;
        }

        if (directory)
        {
            if (depth < MaximumDepth)
            {
                pending.Enqueue((entry, depth + 1));
            }

            return;
        }

        var relative = Path.GetRelativePath(root, entry).Replace(Path.DirectorySeparatorChar, '/');
        if (relative.Length <= MaximumPathLength && relative.Contains(query, StringComparison.OrdinalIgnoreCase)
            && (IsBinaryPreview(entry) || new FileInfo(entry).Length <= MaximumFileBytes))
        {
            matches.Add(relative);
        }
    }

    /// <summary>Prepares a temporary sibling and rechecks the opened version before committing.</summary>
    /// <param name="root">The project root.</param>
    /// <param name="relative">The relative file.</param>
    /// <param name="original">The editor's reviewed version.</param>
    /// <param name="text">The replacement text.</param>
    /// <param name="authorized">Checks the current host policy.</param>
    /// <param name="token">Stops preparation.</param>
    /// <returns>The save operation.</returns>
    /// <exception cref="IOException">The reviewed version is stale or the requested text is unsuitable.</exception>
    private static async Task SaveCoreAsync(string root, string relative, string original, string text, Func<bool>? authorized, CancellationToken token)
    {
        var path = Resolve(root, relative);
        RequireWrite(path, authorized);
        var before = await ReadBytesAsync(path, token).ConfigureAwait(false);
        if (original is null || text is null || !string.Equals(Decode(before), original, StringComparison.Ordinal))
        {
            throw new IOException("The file changed after it was opened. Reload it before saving. The editor text has been retained.");
        }

        var content = Encode(text, HasPreamble(before));
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".agentgrid-edit-{Guid.NewGuid():N}.tmp");
        try
        {
            await WriteTemporaryAsync(temporary, path, content, token).ConfigureAwait(false);
            var origin = await PrepareOriginAsync(root, path, temporary, token).ConfigureAwait(false);
            var currentPath = Resolve(root, relative);
            var current = await ReadBytesAsync(currentPath, token).ConfigureAwait(false);
            if (!before.AsSpan().SequenceEqual(current))
            {
                throw new IOException("The file changed while the save was prepared. Reload it before saving.");
            }

            token.ThrowIfCancellationRequested();
            RequireWrite(Resolve(root, relative), authorized);
            File.Replace(temporary, currentPath, null);
            await PublishOriginAsync(origin).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Revalidates host and OS write access before the atomic replacement.</summary>
    /// <param name="path">The existing path.</param>
    /// <param name="authorized">Checks the active host limits.</param>
    /// <exception cref="IOException">Editing has been disabled.</exception>
    private static void RequireWrite(string path, Func<bool>? authorized)
    {
        if (authorized?.Invoke() == false || (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
        {
            throw new IOException("The selected file or host is read-only.");
        }

        using var check = File.OpenHandle(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
    }

    /// <summary>Writes a fresh bounded sibling while retaining Unix permission bits.</summary>
    /// <param name="temporary">The fresh sibling path.</param>
    /// <param name="original">The original path whose metadata is preserved.</param>
    /// <param name="content">The complete replacement bytes.</param>
    /// <param name="token">Stops writing before publication.</param>
    /// <returns>The write operation.</returns>
    private static async Task WriteTemporaryAsync(string temporary, string original, byte[] content, CancellationToken token)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = File.GetUnixFileMode(original);
        }

        await using var stream = new FileStream(temporary, options);
        await stream.WriteAsync(content, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }

    /// <summary>Reads a regular file through a bounded asynchronous stream.</summary>
    /// <param name="path">The validated absolute path.</param>
    /// <param name="token">Stops reading.</param>
    /// <returns>The existing bytes including a byte order mark.</returns>
    /// <exception cref="IOException">The file is oversized, linked or changed during the read.</exception>
    private static async Task<byte[]> ReadBytesAsync(string path, CancellationToken token)
    {
        CheckAncestors(path);
        await using var stream = new FileStream(path, new FileStreamOptions { Mode = FileMode.Open, Access = FileAccess.Read, Share = FileShare.Read, Options = FileOptions.Asynchronous });
        CheckAncestors(path);
        var length = stream.Length;
        if (length > MaximumFileBytes)
        {
            throw new IOException("Choose a UTF-8 file of at most 1 MiB.");
        }

        var content = new byte[checked((int)length)];
        await stream.ReadExactlyAsync(content, token).ConfigureAwait(false);
        if (stream.Length != length)
        {
            throw new IOException("The file changed while it was being read. Open it again.");
        }

        return content;
    }

    /// <summary>Decodes strict UTF-8 without exposing a byte order mark as editor content.</summary>
    /// <param name="content">The existing file bytes.</param>
    /// <returns>The editable text.</returns>
    /// <exception cref="IOException">The file contains binary data.</exception>
    private static string Decode(byte[] content)
    {
        var offset = HasPreamble(content) ? _preamble.Length : 0;
        var text = _utf8.GetString(content, offset, content.Length - offset);
        if (text.Contains('\0', StringComparison.Ordinal))
        {
            throw new IOException("Binary files cannot be edited as UTF-8 text.");
        }

        return text;
    }

    /// <summary>Encodes a bounded replacement with the existing preamble choice.</summary>
    /// <param name="text">The edited text.</param>
    /// <param name="preamble">Whether the existing file has a byte order mark.</param>
    /// <returns>The replacement bytes.</returns>
    /// <exception cref="IOException">The edited content is binary or oversized.</exception>
    private static byte[] Encode(string text, bool preamble)
    {
        if (text.Contains('\0', StringComparison.Ordinal) || _utf8.GetByteCount(text) > MaximumFileBytes)
        {
            throw new IOException("Save at most 1 MiB of UTF-8 text without binary content.");
        }

        var bytes = _utf8.GetBytes(text);
        var content = preamble ? [.. _preamble, .. bytes] : bytes;
        if (content.Length > MaximumFileBytes)
        {
            throw new IOException("The UTF-8 byte order mark would exceed the 1 MiB file limit.");
        }

        return content;
    }

    /// <summary>Detects the existing UTF-8 marker.</summary>
    /// <param name="content">The file bytes.</param>
    /// <returns>Whether a marker is present.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool HasPreamble(byte[] content) => content.AsSpan().StartsWith(_preamble);

    /// <summary>Resolves only existing eligible file components inside the selected root.</summary>
    /// <param name="root">The selected project root.</param>
    /// <param name="relative">The portable relative path.</param>
    /// <returns>The validated file path.</returns>
    /// <exception cref="IOException">A component is outside the project, hidden, linked or missing.</exception>
    private static string Resolve(string root, string relative)
    {
        var fullRoot = CheckRoot(root);
        if (string.IsNullOrEmpty(relative) || relative.Length > MaximumPathLength || Path.IsPathRooted(relative) || relative.Contains(':', StringComparison.Ordinal))
        {
            throw new IOException("Choose an existing relative file inside the selected project.");
        }

        var name = OperatingSystem.IsWindows() ? relative.Replace('\\', '/') : relative;
        var parts = name.Split('/');
        if (!IsTextName(parts[^1]))
        {
            throw new IOException("Only workspace text files can be edited.");
        }

        var current = fullRoot;
        for (var index = 0; index < parts.Length; index++)
        {
            var part = parts[index];
            ValidatePart(part);
            current = Path.Combine(current, part);
            var attributes = File.GetAttributes(current);
            var directory = index < parts.Length - 1;
            if (!AllowedComponent(part, directory, attributes) || directory != ((attributes & FileAttributes.Directory) != 0))
            {
                throw new IOException("Hidden, linked, secret and non-text workspace files cannot be edited.");
            }
        }

        return current;
    }

    /// <summary>Checks a portable path component before filesystem normalization.</summary>
    /// <param name="part">The component.</param>
    /// <exception cref="IOException">The component can escape or be normalized ambiguously.</exception>
    private static void ValidatePart(string part)
    {
        if (part.Length == 0 || part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ') || part.Contains('\\', StringComparison.Ordinal)
            || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new IOException("The workspace path contains an unsafe component.");
        }
    }

    /// <summary>Allows source paths while excluding hidden credentials and generated directories.</summary>
    /// <param name="name">One file or directory name.</param>
    /// <param name="directory">Whether this is a directory.</param>
    /// <param name="attributes">The current filesystem attributes.</param>
    /// <returns>Whether the component can be exposed by the local text editor.</returns>
    private static bool AllowedComponent(string name, bool directory, FileAttributes attributes)
    {
        if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0 || IsSecretName(name))
        {
            return false;
        }

        var safeHidden = directory ? name.Equals(".github", StringComparison.OrdinalIgnoreCase) : _dotFiles.Contains(name);
        if ((name.StartsWith('.') || (attributes & FileAttributes.Hidden) != 0) && !safeHidden)
        {
            return false;
        }

        return directory ? name.ToUpperInvariant() is not ("NODE_MODULES" or "BIN" or "OBJ") : IsWorkspaceFile(name);
    }

    /// <summary>Recognizes text files and read-only previews.</summary>
    /// <param name="name">The component name.</param>
    /// <returns>Whether the file can be listed.</returns>
    private static bool IsWorkspaceFile(string name) => IsTextName(name) || IsBinaryPreview(name);

    /// <summary>Recognizes ordinary text formats, active plugin formats and safe extensionless project files.</summary>
    /// <param name="name">The file name.</param>
    /// <returns>Whether strict UTF-8 decoding may be offered.</returns>
    private static bool IsTextName(string name) => _dotFiles.Contains(name) || _extensions.Contains(Path.GetExtension(name))
        || name.ToUpperInvariant() is "DOCKERFILE" or "MAKEFILE" or "README" or "LICENSE" or "NOTICE"
        || (!IsBinaryPreview(name) && Array.Exists(PluginRuntime.Active, plugin => plugin.Extension.Length > 0
            && string.Equals(plugin.Extension, Path.GetExtension(name), StringComparison.OrdinalIgnoreCase)));

    /// <summary>Rejects common credential file names regardless of capitalization.</summary>
    /// <param name="name">The component name.</param>
    /// <returns>Whether the name identifies credentials or secrets.</returns>
    private static bool IsSecretName(string name) => name.StartsWith(".env", StringComparison.OrdinalIgnoreCase)
        || name.ToUpperInvariant() is "SECRETS.JSON" or "CREDENTIALS.JSON" or "LOCAL.SETTINGS.JSON" or "ID_RSA" or "ID_ED25519";

    /// <summary>Requires an existing absolute directory with no linked ancestors.</summary>
    /// <param name="root">The selected project directory.</param>
    /// <returns>The normalized absolute directory.</returns>
    /// <exception cref="IOException">The root is missing, relative or linked.</exception>
    private static string CheckRoot(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
        {
            throw new IOException("Select an existing absolute local project folder.");
        }

        var full = Path.TrimEndingDirectorySeparator(StoragePath.FullName(root));
        CheckAncestors(full);
        if (!Directory.Exists(full))
        {
            throw new IOException("The selected local project directory is missing.");
        }

        return full;
    }

    /// <summary>Rejects links at every existing filesystem ancestor.</summary>
    /// <param name="path">The normalized file or directory path.</param>
    /// <exception cref="IOException">An ancestor is linked or inaccessible.</exception>
    private static void CheckAncestors(string path)
    {
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0 || IsSecretDirectory(Path.GetFileName(current)))
            {
                throw new IOException("Choose workspace files and folders reached without symbolic links.");
            }
        }
    }

    /// <summary>Prevents explicitly chosen roots from reaching known private metadata or credential stores.</summary>
    /// <param name="name">One ancestor directory name.</param>
    /// <returns>Whether that ancestor is reserved for credentials or repository internals.</returns>
    private static bool IsSecretDirectory(string name) => name.ToUpperInvariant() is ".GIT" or ".HG" or ".SVN" or ".SSH" or ".AWS" or ".AZURE" or ".GNUPG" or ".KUBE" or ".SECRETS";

    /// <summary>Sorts the bounded relative result list without reading file content.</summary>
    /// <param name="matches">The matching paths.</param>
    /// <returns>The ordinal sorted paths.</returns>
    private static string[] Sorted(List<string> matches)
    {
        matches.Sort(StringComparer.Ordinal);
        return [.. matches];
    }
}
