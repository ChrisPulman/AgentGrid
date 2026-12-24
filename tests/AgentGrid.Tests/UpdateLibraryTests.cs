// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.App.Services;
using AgentGrid.Core.Updates;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests where a master finds the files of its version.</summary>
internal sealed class UpdateLibraryTests
{
    /// <summary>The name of a file.</summary>
    private const string Name = "agentgrid-node";

    /// <summary>A platform with zip files.</summary>
    private const string Windows = "win-arm64";

    /// <summary>A platform with compressed tar files.</summary>
    private const string Linux = "linux-riscv64";

    /// <summary>The name of the folder for downloads.</summary>
    private const string Cache = "cache";

    /// <summary>The content of the file.</summary>
    private static readonly byte[] _content = [.. "new version"u8];

    /// <summary>The files of this computer come from its own programs, without a download.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OwnFilesComeFromHere()
    {
        using var publisher = new TestPublisher();
        using var programs = new TestPrograms();
        var file = TestPublisher.Describe(TestPrograms.Names[0], TestPrograms.Old);
        var library = new UpdateLibrary(publisher.Pack(TestPublisher.Newer, file), programs.Path, Path.Combine(programs.Path, Cache), Offline);

        await using (var content = await library.OpenAsync(file, CancellationToken.None))
        {
            await Assert.That(await ReadAsync(content)).IsEqualTo(TestPrograms.Old);
        }

        // Another version is in the place of the program now, so its file is not the one of the list any more.
        programs.Write(file.Name, TestPrograms.New);
        await Assert.That(async () => await library.OpenAsync(file, CancellationToken.None)).Throws<IOException>();
    }

    /// <summary>The files of another platform come from the release once, and then from the disk.</summary>
    /// <param name="platform">The platform.</param>
    /// <param name="ending">The kind of archive.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(Windows, ".zip")]
    [Arguments(Linux, ".tar.gz")]
    internal async Task OtherFilesComeFromTheRelease(string platform, string ending)
    {
        using var publisher = new TestPublisher();
        using var folder = new TestFolder();
        var file = TestPublisher.Describe(platform, Name, _content);
        var asked = new List<string>();
        var library = new UpdateLibrary(publisher.Pack("99.1.0+build", file), folder.Path, Path.Combine(folder.Path, Cache), Download);
        for (var time = 0; time <= 1; time++)
        {
            await using var content = await library.OpenAsync(file, CancellationToken.None);
            await Assert.That(await ReadAsync(content)).IsEqualTo(TestPrograms.New);
        }

        await Assert.That(asked).HasSingleItem();
        await Assert.That(asked[0]).IsEqualTo($"https://github.com/ChrisPulman/AgentGrid/releases/download/v99.1.0/agentgrid-99.1.0-{platform}{ending}");
        await Assert.That(Directory.GetFiles(Path.Combine(folder.Path, Cache))).HasSingleItem();

        async Task<Stream> Download(Uri address, CancellationToken cancellationToken)
        {
            asked.Add(address.ToString());
            cancellationToken.ThrowIfCancellationRequested();
            return await PackAsync(platform, _content);
        }
    }

    /// <summary>What the release has must be what the publisher has signed.</summary>
    /// <param name="platform">The platform.</param>
    /// <param name="content">What the release has instead.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(Windows, "bad version")]
    [Arguments(Linux, "bad version")]
    [Arguments(Windows, "a much longer version")]
    [Arguments(Linux, "short")]
    internal async Task ChangedReleaseIsRefused(string platform, string content)
    {
        using var publisher = new TestPublisher();
        using var folder = new TestFolder();
        var file = TestPublisher.Describe(platform, Name, _content);
        var library = new UpdateLibrary(
            publisher.Pack(TestPublisher.Newer, file),
            folder.Path,
            Path.Combine(folder.Path, Cache),
            async (_, _) => await PackAsync(platform, Encoding.UTF8.GetBytes(content)));

        await Assert.That(async () => await library.OpenAsync(file, CancellationToken.None)).Throws<IOException>();
        await Assert.That(Array.Exists(Directory.GetFiles(Path.Combine(folder.Path, Cache)), static path => path.EndsWith(".part", StringComparison.Ordinal))).IsFalse();
    }

    /// <summary>A build that does not come from a release has nothing to send.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OtherBuildsHaveNoFiles()
    {
        using var publisher = new TestPublisher();
        using var folder = new TestFolder();
        await Assert.That(UpdateLibrary.Load(folder.Path, folder.Path)).IsNull();
        await File.WriteAllBytesAsync(Path.Combine(folder.Path, UpdatePackage.FileName), publisher.Sign(ProgramVersion.Current, TestPrograms.Describe()));
        await Assert.That(UpdateLibrary.Load(folder.Path, folder.Path)).IsNull();
    }

    /// <summary>Plays a computer without a way to the internet.</summary>
    /// <param name="address">What is asked for.</param>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>Never a stream.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<Stream> Offline(Uri address, CancellationToken cancellationToken) => Task.FromException<Stream>(new HttpRequestException($"{address} cannot be reached."));

    /// <summary>Reads a text.</summary>
    /// <param name="content">Where it is.</param>
    /// <returns>The text.</returns>
    private static async Task<string> ReadAsync(Stream content)
    {
        using var reader = new StreamReader(content, leaveOpen: true);
        return await reader.ReadToEndAsync();
    }

    /// <summary>Packs a file as a release does.</summary>
    /// <param name="platform">The platform.</param>
    /// <param name="content">The content of the file.</param>
    /// <returns>The archive.</returns>
    private static async Task<Stream> PackAsync(string platform, byte[] content)
    {
        var archive = new MemoryStream();
        if (platform == Windows)
        {
            await using var zip = await ZipArchive.CreateAsync(archive, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null);
            await using var entry = await zip.CreateEntry(Name).OpenAsync();
            await entry.WriteAsync(content);
        }
        else
        {
            await using var compressed = new GZipStream(archive, CompressionLevel.Fastest, leaveOpen: true);
            await using var tar = new TarWriter(compressed);
            await tar.WriteEntryAsync(new PaxTarEntry(TarEntryType.RegularFile, $"agentgrid-99.1.0-{platform}/{Name}") { DataStream = new MemoryStream(content) });
        }

        archive.Position = 0;
        return archive;
    }
}
