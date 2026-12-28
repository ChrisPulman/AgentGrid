// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Browsing;

namespace AgentGrid.Tests;

/// <summary>Checks owned storage and the inert, consent-bound import boundary.</summary>
internal sealed class BrowserProfilesTests
{
    /// <summary>The test profile display name.</summary>
    private const string ProfileName = "Research";

    /// <summary>The reviewed viewport width.</summary>
    private const int ReviewedWidth = 1024;

    /// <summary>The smallest payload exceeding the import byte limit.</summary>
    private const int OversizedLength = 65_537;

    /// <summary>Persists a reviewed import and deletes only its owned directory.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task RoundTripsOwnedProfile()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new BrowserProfiles(root);
            var profile = store.Create(ProfileName);
            var preview = BrowserProfiles.Review("{\"bookmarks\":[\"https://example.com/docs\"],\"width\":1024,\"height\":768}");
            var updated = store.Import(profile, preview, true);
            var stored = store.List();
            await Assert.That(stored.Length).IsEqualTo(1);
            await Assert.That(stored[0].Bookmarks.Length).IsEqualTo(1);
            await Assert.That(stored[0].Bookmarks[0]).IsEqualTo("https://example.com/docs");
            await Assert.That(updated.Width).IsEqualTo(ReviewedWidth);
            store.Delete(updated);
            await Assert.That(store.List().Length).IsEqualTo(0);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>Rejects credential-bearing and unsupported imported state.</summary>
    /// <param name="json">The untrusted import.</param>
    /// <returns>The assertion.</returns>
    [Test]
    [Arguments("{\"cookies\":[]}")]
    [Arguments("{\"width\":800,\"width\":900}")]
    [Arguments("{\"bookmarks\":[\"https://user:password@example.com/\"]}")]
    [Arguments("{\"bookmarks\":[\"https://example.com/?token=secret\"]}")]
    [Arguments("{\"bookmarks\":[\"https://example.com/#secret\"]}")]
    [Arguments("{\"bookmarks\":[\"http://example.com/\"]}")]
    [Arguments("{\"bookmarks\":[\"file:///tmp/a\"]}")]
    [Arguments("{\"width\":9000}")]
    internal async Task RejectsUnsafeImports(string json) => await Assert.That(() => BrowserProfiles.Review(json)).Throws<ArgumentException>();

    /// <summary>Requires unchanged review contents and explicit consent without storage mutation.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task BindsConsentToExactPreview()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new BrowserProfiles(root);
            var profile = store.Create(ProfileName);
            var preview = BrowserProfiles.Review("{\"bookmarks\":[\"https://example.com/\"]}");
            await Assert.That(() => store.Import(profile, preview, false)).Throws<InvalidOperationException>();
            preview.Bookmarks[0] = "https://other.example/";
            await Assert.That(() => store.Import(profile, preview, true)).Throws<InvalidOperationException>();
            var stored = store.List();
            await Assert.That(stored.Length).IsEqualTo(1);
            await Assert.That(stored[0].Bookmarks.Length).IsEqualTo(0);
            await Assert.That(static () => BrowserProfiles.Review(new(' ', OversizedLength))).Throws<ArgumentException>();
            await using (var active = new FileStream(Path.Combine(store.DirectoryFor(profile), ".agentgrid-browser.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                await Assert.That(() => store.Delete(profile)).Throws<IOException>();
            }

            await Assert.That(store.List().Length).IsEqualTo(1);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>Refuses to delete a directory whose ownership marker was removed.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task RefusesUnownedDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new BrowserProfiles(root);
            var profile = store.Create(ProfileName);
            var directory = store.DirectoryFor(profile);
            await File.WriteAllTextAsync(Path.Combine(directory, ".agentgrid-profile"), "foreign");
            await Assert.That(() => store.Delete(profile)).Throws<InvalidDataException>();
            await Assert.That(Directory.Exists(directory)).IsTrue();
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
