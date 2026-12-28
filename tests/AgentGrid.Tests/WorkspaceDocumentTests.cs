// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.App.Services;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks explicit UTF encodings, line-ending controls and immutable byte-version conflicts.</summary>
internal sealed class WorkspaceDocumentTests
{
    /// <summary>The local source fixture.</summary>
    private const string SourceName = "document.txt";

    /// <summary>A renamed local source fixture.</summary>
    private const string RenamedName = "renamed.txt";

    /// <summary>The UTF-8 label without a preamble.</summary>
    private const string Utf8Name = "UTF-8";

    /// <summary>The UTF-8 label with a preamble.</summary>
    private const string Utf8BomName = "UTF-8 BOM";

    /// <summary>The UTF-16 little-endian label.</summary>
    private const string Utf16LittleName = "UTF-16 LE";

    /// <summary>The UTF-16 big-endian label.</summary>
    private const string Utf16BigName = "UTF-16 BE";

    /// <summary>The exact line-ending preservation choice.</summary>
    private const string Preserve = "Preserve";

    /// <summary>The mixed line-ending metadata label.</summary>
    private const string MixedName = "Mixed";

    /// <summary>A document containing all three terminator forms and non-ASCII characters.</summary>
    private const string MixedText = "alpha Ω\r\nbeta 😀\ngamma\rfinal";

    /// <summary>The edited mixed-ending document.</summary>
    private const string EditedText = "ALPHA Ω\r\nbeta 😀\ngamma\rfinal";

    /// <summary>Verifies an editor save survives a short exclusive lock without losing the edit.</summary>
    /// <returns>The save checks.</returns>
    [Test]
    internal async Task SaveAfterTransientLock()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        await File.WriteAllTextAsync(path, SourceName);
        var document = await WorkspaceFiles.OpenAsync(folder.Path, SourceName, CancellationToken.None);
        Task<WorkspaceDocument> pending;
        await using (var handle = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            pending = WorkspaceFiles.WriteAsync(folder.Path, SourceName, document, MixedText, (document.Encoding, Preserve), static () => true, CancellationToken.None);
        }

        var saved = await pending;
        await Assert.That(saved.Text).IsEqualTo(MixedText);
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(MixedText);
    }

    /// <summary>All supported encodings retain text and report mixed line-ending metadata.</summary>
    /// <param name="encoding">The original encoding label.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(Utf8Name)]
    [Arguments(Utf8BomName)]
    [Arguments(Utf16LittleName)]
    [Arguments(Utf16BigName)]
    internal async Task OpensEachSupportedUtfEncoding(string encoding)
    {
        using var folder = new TestFolder();
        await File.WriteAllBytesAsync(Path.Combine(folder.Path, SourceName), Encoded(MixedText, encoding));
        var document = await WorkspaceFiles.OpenAsync(folder.Path, SourceName, CancellationToken.None);
        await Assert.That(document.Text).IsEqualTo(MixedText);
        await Assert.That(document.Encoding).IsEqualTo(encoding);
        await Assert.That(document.Endings).IsEqualTo(MixedName);
    }

    /// <summary>Unchanged text and format remain byte-for-byte identical without replacing the original file.</summary>
    /// <param name="encoding">The original encoding label.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(Utf8Name)]
    [Arguments(Utf8BomName)]
    [Arguments(Utf16LittleName)]
    [Arguments(Utf16BigName)]
    internal async Task UnchangedDocumentPreservesExactBytesAndTimestamp(string encoding)
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        var bytes = Encoded(MixedText, encoding);
        await File.WriteAllBytesAsync(path, bytes);
        File.SetLastWriteTimeUtc(path, DateTime.UnixEpoch);
        var time = File.GetLastWriteTimeUtc(path);
        var document = await WorkspaceFiles.OpenAsync(folder.Path, SourceName, CancellationToken.None);
        var saved = await WorkspaceFiles.WriteAsync(folder.Path, SourceName, document, document.Text, (encoding, Preserve), static () => true, CancellationToken.None);
        await Assert.That(await MatchesFileBytesAsync(path, bytes)).IsTrue();
        await Assert.That(File.GetLastWriteTimeUtc(path)).IsEqualTo(time);
        await Assert.That(saved.Text).IsEqualTo(MixedText);
        await Assert.That(saved.Endings).IsEqualTo(MixedName);
    }

    /// <summary>Explicit ending choices normalize CRLF, lone LF and lone CR without doubling returns.</summary>
    /// <param name="endings">The requested line-ending label.</param>
    /// <param name="text">The expected normalized text.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("LF", "alpha Ω\nbeta 😀\ngamma\nfinal")]
    [Arguments("CRLF", "alpha Ω\r\nbeta 😀\r\ngamma\r\nfinal")]
    [Arguments("CR", "alpha Ω\rbeta 😀\rgamma\rfinal")]
    internal async Task ExplicitEndingsNormalizeMixedDocuments(string endings, string text)
    {
        using var folder = new TestFolder();
        await File.WriteAllBytesAsync(Path.Combine(folder.Path, SourceName), Encoded(MixedText, Utf8BomName));
        var document = await WorkspaceFiles.OpenAsync(folder.Path, SourceName, CancellationToken.None);
        var saved = await WorkspaceFiles.WriteAsync(folder.Path, SourceName, document, document.Text, (Utf8BomName, endings), static () => true, CancellationToken.None);
        await Assert.That(saved.Text).IsEqualTo(text);
        await Assert.That(saved.Endings).IsEqualTo(endings);
        await Assert.That(saved.Encoding).IsEqualTo(Utf8BomName);
    }

    /// <summary>Preserve keeps each supplied terminator even when text content changes.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PreserveRetainsMixedEndingsDuringAnEdit()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        await File.WriteAllBytesAsync(path, Encoded(MixedText, Utf16LittleName));
        var document = await WorkspaceFiles.OpenAsync(folder.Path, SourceName, CancellationToken.None);
        var saved = await WorkspaceFiles.WriteAsync(folder.Path, SourceName, document, EditedText, (Utf16LittleName, Preserve), static () => true, CancellationToken.None);
        await Assert.That(saved.Text).IsEqualTo(EditedText);
        await Assert.That(saved.Endings).IsEqualTo(MixedName);
        await Assert.That(await MatchesFileBytesAsync(path, Encoded(EditedText, Utf16LittleName))).IsTrue();
    }

    /// <summary>A deliberate encoding conversion updates its preamble and yields a reusable new byte snapshot.</summary>
    /// <param name="encoding">The selected target encoding.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(Utf8Name)]
    [Arguments(Utf8BomName)]
    [Arguments(Utf16LittleName)]
    [Arguments(Utf16BigName)]
    internal async Task EncodingChoiceConvertsCompleteDocument(string encoding)
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        await File.WriteAllBytesAsync(path, Encoded(MixedText, Utf8Name));
        var document = await WorkspaceFiles.OpenAsync(folder.Path, SourceName, CancellationToken.None);
        var saved = await WorkspaceFiles.WriteAsync(folder.Path, SourceName, document, EditedText, (encoding, Preserve), static () => true, CancellationToken.None);
        await Assert.That(await MatchesFileBytesAsync(path, Encoded(EditedText, encoding))).IsTrue();
        await Assert.That(saved.Encoding).IsEqualTo(encoding);
        var opened = await WorkspaceFiles.OpenAsync(folder.Path, SourceName, CancellationToken.None);
        await Assert.That(opened.Text).IsEqualTo(EditedText);
        await Assert.That(opened.Encoding).IsEqualTo(encoding);
        _ = await WorkspaceFiles.WriteAsync(folder.Path, SourceName, saved, saved.Text, (encoding, Preserve), static () => true, CancellationToken.None);
    }

    /// <summary>A concurrent preamble or byte-order change is a conflict even when decoded text is unchanged.</summary>
    /// <param name="initial">The original encoding.</param>
    /// <param name="external">The encoding written by another editor.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(Utf8Name, Utf8BomName)]
    [Arguments(Utf16LittleName, Utf16BigName)]
    internal async Task ByteOnlyExternalChangeRejectsSave(string initial, string external)
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        await File.WriteAllBytesAsync(path, Encoded(MixedText, initial));
        var document = await WorkspaceFiles.OpenAsync(folder.Path, SourceName, CancellationToken.None);
        var externalBytes = Encoded(MixedText, external);
        await File.WriteAllBytesAsync(path, externalBytes);
        await Assert.That(async () => await WorkspaceFiles.WriteAsync(
            folder.Path,
            SourceName,
            document,
            EditedText,
            (initial, Preserve),
            static () => true,
            CancellationToken.None)).Throws<IOException>();
        await Assert.That(await MatchesFileBytesAsync(path, externalBytes)).IsTrue();
    }

    /// <summary>A snapshot must be explicitly relocated after a file rename.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ExplicitRenameRelocatesOnlyTheSnapshotBinding()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        var renamed = Path.Combine(folder.Path, RenamedName);
        await File.WriteAllBytesAsync(path, Encoded(MixedText, Utf8BomName));
        var document = await WorkspaceFiles.OpenAsync(folder.Path, SourceName, CancellationToken.None);
        File.Move(path, renamed);
        await Assert.That(async () => await WorkspaceFiles.WriteAsync(
            folder.Path,
            RenamedName,
            document,
            EditedText,
            (Utf8BomName, Preserve),
            static () => true,
            CancellationToken.None)).Throws<IOException>();
        var relocated = document.Relocate(RenamedName);
        var saved = await WorkspaceFiles.WriteAsync(folder.Path, RenamedName, relocated, EditedText, (Utf8BomName, Preserve), static () => true, CancellationToken.None);
        await Assert.That(saved.Text).IsEqualTo(EditedText);
        await Assert.That(File.Exists(path)).IsFalse();
        await Assert.That(await MatchesFileBytesAsync(renamed, Encoded(EditedText, Utf8BomName))).IsTrue();
        await Assert.That(() => document.Relocate("../outside.txt")).Throws<IOException>();
    }

    /// <summary>A revoked write grant prevents replacement even after document preparation.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RevokedAuthorizationPreservesOriginalBytes()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        var bytes = Encoded(MixedText, Utf16BigName);
        await File.WriteAllBytesAsync(path, bytes);
        var document = await WorkspaceFiles.OpenAsync(folder.Path, SourceName, CancellationToken.None);
        var checks = 0;
        await Assert.That(async () => await WorkspaceFiles.WriteAsync(
            folder.Path,
            SourceName,
            document,
            EditedText,
            (Utf16BigName, Preserve),
            () =>
            {
                checks++;
                return checks == 1;
            },
            CancellationToken.None)).Throws<IOException>();
        await Assert.That(await MatchesFileBytesAsync(path, bytes)).IsTrue();
        await Assert.That(Directory.GetFiles(folder.Path, ".agentgrid-edit-*.tmp")).IsEmpty();
    }

    /// <summary>Invalid UTF-16 payloads cannot be accepted as an editable document.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MalformedUtf16IsRejected()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        await File.WriteAllBytesAsync(path, [.. Encoding.Unicode.GetPreamble(), (byte)'a']);
        await Assert.That(async () => await WorkspaceFiles.OpenAsync(folder.Path, SourceName, CancellationToken.None)).Throws<IOException>();
        await File.WriteAllBytesAsync(path, [.. Encoding.Unicode.GetPreamble(), 0, 0]);
        await Assert.That(async () => await WorkspaceFiles.OpenAsync(folder.Path, SourceName, CancellationToken.None)).Throws<IOException>();
    }

    /// <summary>Unsupported format choices never write a partial conversion.</summary>
    /// <param name="encoding">The unsupported encoding or a valid baseline.</param>
    /// <param name="endings">The unsupported ending choice or a valid baseline.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("ASCII", Preserve)]
    [Arguments(Utf8Name, MixedName)]
    internal async Task UnsupportedFormatLeavesOriginal(string encoding, string endings)
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        var bytes = Encoded(MixedText, Utf8Name);
        await File.WriteAllBytesAsync(path, bytes);
        var document = await WorkspaceFiles.OpenAsync(folder.Path, SourceName, CancellationToken.None);
        await Assert.That(async () => await WorkspaceFiles.WriteAsync(
            folder.Path,
            SourceName,
            document,
            EditedText,
            (encoding, endings),
            static () => true,
            CancellationToken.None)).Throws<IOException>();
        await Assert.That(await MatchesFileBytesAsync(path, bytes)).IsTrue();
    }

    /// <summary>Encoding expansion and its preamble cannot exceed the existing file-size budget.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OversizedEncodingConversionPreservesOriginal()
    {
        const int HalfLimit = 512 * 1024;
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        var text = new string('x', HalfLimit);
        var bytes = Encoded(text, Utf8Name);
        await File.WriteAllBytesAsync(path, bytes);
        var document = await WorkspaceFiles.OpenAsync(folder.Path, SourceName, CancellationToken.None);
        await Assert.That(async () => await WorkspaceFiles.WriteAsync(
            folder.Path,
            SourceName,
            document,
            text,
            (Utf16LittleName, Preserve),
            static () => true,
            CancellationToken.None)).Throws<IOException>();
        await Assert.That(await MatchesFileBytesAsync(path, bytes)).IsTrue();
    }

    /// <summary>A preamble-only document is valid text with no line-ending convention.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task EmptyUtf16DocumentRetainsItsPreamble()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SourceName);
        var bytes = Encoded(string.Empty, Utf16BigName);
        await File.WriteAllBytesAsync(path, bytes);
        var document = await WorkspaceFiles.OpenAsync(folder.Path, SourceName, CancellationToken.None);
        await Assert.That(document.Text).IsEmpty();
        await Assert.That(document.Endings).IsEqualTo("None");
        _ = await WorkspaceFiles.WriteAsync(folder.Path, SourceName, document, document.Text, (Utf16BigName, Preserve), static () => true, CancellationToken.None);
        await Assert.That(await MatchesFileBytesAsync(path, bytes)).IsTrue();
    }

    /// <summary>Builds strict expected bytes independently from the production document codec.</summary>
    /// <param name="text">The source text.</param>
    /// <param name="encoding">The expected format.</param>
    /// <returns>The encoded bytes including the selected preamble.</returns>
    private static byte[] Encoded(string text, string encoding)
    {
        Encoding codec = encoding switch
        {
            Utf8BomName => new UTF8Encoding(true, true),
            Utf16LittleName => new UnicodeEncoding(false, true, true),
            Utf16BigName => new UnicodeEncoding(true, true, true),
            _ => new UTF8Encoding(false, true),
        };
        return [.. codec.GetPreamble(), .. codec.GetBytes(text)];
    }

    /// <summary>Compares the exact persisted order of every byte.</summary>
    /// <param name="path">The existing file.</param>
    /// <param name="expected">The expected full bytes.</param>
    /// <returns>Whether the complete byte sequence matches.</returns>
    private static async Task<bool> MatchesFileBytesAsync(string path, byte[] expected)
    {
        var actual = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
        return actual.AsSpan().SequenceEqual(expected);
    }
}
