// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using AgentGrid.App.Services.Teams;

namespace AgentGrid.Tests;

/// <summary>Checks portable Teams packages and deployment metadata validation.</summary>
internal sealed class TeamsPackageTests
{
    /// <summary>The test deployment website.</summary>
    private const string Website = "https://example.com";

    /// <summary>The privacy policy URL.</summary>
    private const string Privacy = "https://example.com/privacy?name=\"quoted\"&value=one";

    /// <summary>The terms URL.</summary>
    private const string Terms = "https://example.com/terms";

    /// <summary>The PNG width position.</summary>
    private const int WidthOffset = 16;

    /// <summary>The PNG integer byte count.</summary>
    private const int IntegerLength = 4;

    /// <summary>The required color dimension.</summary>
    private const int ColorSize = 192;

    /// <summary>The required outline dimension.</summary>
    private const int OutlineSize = 32;

    /// <summary>The number of files in a minimal bot package.</summary>
    private const int PackageEntries = 3;

    /// <summary>The relay kit includes its project, source files and public IDs.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RelayKitContainsOnlyPublicConfiguration()
    {
        var tenant = Guid.NewGuid();
        var app = Guid.NewGuid();
        await using var stream = new MemoryStream(TeamsRelayKit.Build(app, tenant));
        await using var archive = new ZipArchive(stream);
        await Assert.That(archive.GetEntry("Program.cs")).IsNotNull();
        await Assert.That(archive.GetEntry("TeamsInbound.cs")).IsNotNull();
        await Assert.That(archive.GetEntry("Dockerfile")).IsNotNull();
        await Assert.That(archive.GetEntry("AgentGrid.TeamsRelay.csproj")).IsNotNull();
        await using var settings = await archive.GetEntry("appsettings.json")!.OpenAsync();
        using var json = await JsonDocument.ParseAsync(settings);
        var teams = json.RootElement.GetProperty("Teams");
        await Assert.That(teams.GetProperty("TenantId").GetGuid()).IsEqualTo(tenant);
        await Assert.That(teams.GetProperty("AppId").GetGuid()).IsEqualTo(app);
        await Assert.That(teams.TryGetProperty("MasterKey", out _)).IsFalse();
        await Assert.That(teams.TryGetProperty("AppSecret", out _)).IsFalse();
    }

    /// <summary>Checks package contents.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task IncludesManifestAndEmbeddedIcons()
    {
        var appId = Guid.NewGuid();
        await using var bytes = new MemoryStream(TeamsPackage.Build(appId, Website, Privacy, Terms));
        await using var zip = new ZipArchive(bytes, ZipArchiveMode.Read);
        await Assert.That(zip.Entries.Count).IsEqualTo(PackageEntries);
        await using var manifestStream = await zip.GetEntry("manifest.json")!.OpenAsync();
        using var manifest = await JsonDocument.ParseAsync(manifestStream);
        var root = manifest.RootElement;
        await Assert.That(root.GetProperty("id").GetString()).IsEqualTo(appId.ToString());
        await Assert.That(root.GetProperty("bots")[0].GetProperty("botId").GetString()).IsEqualTo(appId.ToString());
        await Assert.That(root.GetProperty("developer").GetProperty("privacyUrl").GetString()).IsEqualTo(Privacy);
        await Assert.That(root.TryGetProperty("authorization", out _)).IsFalse();
        await Assert.That(root.TryGetProperty("webApplicationInfo", out _)).IsFalse();
        await CheckIconAsync(zip, "color.png", ColorSize);
        await CheckIconAsync(zip, "outline.png", OutlineSize);
    }

    /// <summary>An empty bot identity cannot generate a usable app.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsEmptyApplicationId() =>
        await Assert.That(static () => TeamsPackage.Build(Guid.Empty, Website, Privacy, Terms)).Throws<ArgumentException>();

    /// <summary>Published metadata must use credential-free absolute HTTPS URLs.</summary>
    /// <param name="url">The invalid URL.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("http://example.com")]
    [Arguments("https://user:password@example.com")]
    [Arguments("/privacy")]
    [Arguments("")]
    internal async Task RejectsInvalidUrls(string url)
    {
        var appId = Guid.NewGuid();
        await Assert.That(() => TeamsPackage.Build(appId, url, Privacy, Terms)).Throws<ArgumentException>();
        await Assert.That(() => TeamsPackage.Build(appId, Website, url, Terms)).Throws<ArgumentException>();
        await Assert.That(() => TeamsPackage.Build(appId, Website, Privacy, url)).Throws<ArgumentException>();
    }

    /// <summary>Checks a packaged PNG's square dimensions.</summary>
    /// <param name="zip">The package.</param>
    /// <param name="name">The root entry name.</param>
    /// <param name="expected">The required dimension.</param>
    /// <returns>The test operation.</returns>
    private static async Task CheckIconAsync(ZipArchive zip, string name, int expected)
    {
        await using var icon = await zip.GetEntry(name)!.OpenAsync();
        await using var bytes = new MemoryStream();
        await icon.CopyToAsync(bytes);
        var png = bytes.ToArray();
        await Assert.That(BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(WidthOffset, IntegerLength))).IsEqualTo(expected);
        await Assert.That(BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(WidthOffset + IntegerLength, IntegerLength))).IsEqualTo(expected);
    }
}
