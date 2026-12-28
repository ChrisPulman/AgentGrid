// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Updates;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests how new versions are found and loaded.</summary>
internal sealed class ReleaseTests
{
    /// <summary>Where the page of the newest release leads to.</summary>
    private const string Tag = "https://github.com/ChrisPulman/AgentGrid/releases/tag/v";

    /// <summary>The version comes from the address of the newest release.</summary>
    /// <param name="address">The address.</param>
    /// <param name="expected">The version.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments($"{Tag}1.2.3", "1.2.3")]
    [Arguments("https://github.com/ChrisPulman/AgentGrid/releases", "")]
    internal async Task VersionIsFound(string address, string expected)
    {
        using var publisher = new TestPublisher();
        var source = new ReleaseSource(string.Empty, (_, _) => Task.FromResult<Uri?>(new(address)), Fail, publisher.Trust);
        await Assert.That(await source.FindLatestAsync(CancellationToken.None)).IsEqualTo(expected);
    }

    /// <summary>The user hears about a newer version once, and can put it off.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NewerVersionIsShown()
    {
        using var publisher = new TestPublisher();
        var latest = "0.0.1";
        using var release = new ReleaseViewModel(null) { Source = new(string.Empty, (_, _) => Task.FromResult<Uri?>(new($"{Tag}{latest}")), Fail, publisher.Trust) };
        await release.CheckAsync();
        await Assert.That(release.IsShown).IsFalse();
        await Assert.That(release.Text).Contains($"Stable · The newest version is {latest}.");
        await Assert.That(release.Text).Contains(ProgramVersion.Shorten(ProgramVersion.Current));

        latest = TestPublisher.Newer;
        await release.CheckAsync();
        await release.CheckAsync();
        await Assert.That((release.IsShown, release.Title)).IsEqualTo((true, $"AgentGrid {TestPublisher.Newer} is available"));
        await Assert.That(release.IsShown).IsTrue();
        release.Postpone();
        await release.CheckAsync();
        await Assert.That((release.IsShown, release.IsNewer)).IsEqualTo((false, true));
    }

    /// <summary>Without the internet the check only says so.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NoInternetIsNoProblem()
    {
        using var publisher = new TestPublisher();
        using var release = new ReleaseViewModel(null) { Source = new(string.Empty, static (_, _) => throw new HttpRequestException("No line."), Fail, publisher.Trust) };
        await release.CheckAsync();
        await Assert.That((release.IsShown, release.IsBusy, release.Text)).IsEqualTo((false, false, "GitHub cannot be reached."));
    }

    /// <summary>A signed release is loaded once, and one of somebody else is refused.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OnlySignedReleasesAreLoaded()
    {
        using var publisher = new TestPublisher();
        using var stranger = new TestPublisher();
        using var folder = new TestFolder();
        var files = TestPrograms.Describe();
        var signer = publisher;
        var asked = new List<Uri>();
        var source = new ReleaseSource(folder.Path, static (_, _) => Task.FromResult<Uri?>(null), Download, publisher.Trust);
        var library = await source.LoadAsync(TestPublisher.Newer, CancellationToken.None);
        await using (var content = await library.OpenAsync(files[0], CancellationToken.None))
        {
            using var reader = new StreamReader(content);
            await Assert.That(await reader.ReadToEndAsync()).IsEqualTo(TestPrograms.New);
        }

        await Assert.That(asked).HasSingleItem();
        await Assert.That(asked[0]).IsEqualTo(UpdateLibrary.GetAddress(TestPublisher.Newer, RuntimeInformation.RuntimeIdentifier));
        await Assert.That(async () => await source.LoadAsync("99.2.0", CancellationToken.None)).Throws<InvalidDataException>();
        signer = stranger;
        await Assert.That(async () => await source.LoadAsync(TestPublisher.Newer, CancellationToken.None)).Throws<InvalidDataException>();

        async Task<Stream> Download(Uri address, CancellationToken cancellationToken)
        {
            asked.Add(address);
            return await PackAsync(signer.Sign(TestPublisher.Newer, files), files, cancellationToken);
        }
    }

    /// <summary>The node of this computer gets the release and installs it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReleaseReachesTheNode()
    {
        await using var node = new UpdatableNode();
        using var folder = new TestFolder();
        await using var master = new TestMaster(node.Host.Endpoint);
        await master.ReadyAsync();
        var files = TestPrograms.Describe();
        using var own = new HostUpdateViewModel(master.Link, static (_, _) => { });
        using var release = new ReleaseViewModel(own)
        {
            Source = new(
                folder.Path,
                static (_, _) => Task.FromResult<Uri?>(new($"{Tag}{TestPublisher.Newer}")),
                async (_, token) => await PackAsync(node.Package.Content, files, token),
                node.Trust),
        };
        await release.CheckAsync();
        await release.UpdateAsync();
        await Assert.That(release.IsByHand).IsFalse();
        await node.Host.RunUntilAsync(CancellationToken.None);
        await node.StopAsync();
        await Assert.That(node.Programs.IsNew()).IsTrue();
    }

    /// <summary>Loads nothing.</summary>
    /// <param name="address">The address.</param>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>A task that fails.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<Stream> Fail(Uri address, CancellationToken cancellationToken) => Task.FromException<Stream>(new HttpRequestException($"{address} cannot be reached."));

    /// <summary>Packs a release for this computer.</summary>
    /// <param name="list">The signed list.</param>
    /// <param name="files">The files of the new version.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The package.</returns>
    private static async Task<Stream> PackAsync(byte[] list, UpdateFile[] files, CancellationToken cancellationToken)
    {
        var archive = new MemoryStream();
        var contents = new List<(string Name, byte[] Content)> { (UpdatePackage.FileName, list) };
        contents.AddRange(Array.ConvertAll(files, static file => (file.Name, "new version"u8.ToArray())));
        if (OperatingSystem.IsWindows())
        {
            await using var zip = await ZipArchive.CreateAsync(archive, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, cancellationToken);
            foreach (var (name, content) in contents)
            {
                await using var entry = await zip.CreateEntry(name).OpenAsync(cancellationToken);
                await entry.WriteAsync(content, cancellationToken);
            }
        }
        else
        {
            await using var compressed = new GZipStream(archive, CompressionLevel.Fastest, leaveOpen: true);
            await using var tar = new TarWriter(compressed);
            foreach (var (name, content) in contents)
            {
                await tar.WriteEntryAsync(new PaxTarEntry(TarEntryType.RegularFile, $"agentgrid/{name}") { DataStream = new MemoryStream(content) }, cancellationToken);
            }
        }

        archive.Position = 0;
        return archive;
    }
}
