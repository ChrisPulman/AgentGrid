// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.App.Services;
using AgentGrid.Core.Updates;

namespace AgentGrid.Tests;

/// <summary>Checks explicit stable and preview release discovery.</summary>
internal sealed class ReleaseChannelTests
{
    /// <summary>A sample prerelease used by channel checks.</summary>
    private const string PreviewVersion = "1.2.3-preview.4";

    /// <summary>A listing with ordered previews, a draft, and an unsafe tag.</summary>
    private const string PreviewListing = """
        [{"draft":false,"tag_name":"v2.0.0-preview.2"},
         {"draft":false,"tag_name":"v2.0.0-preview.10"},
         {"draft":true,"tag_name":"v9.0.0"},
         {"draft":false,"tag_name":"v99.0.0-../../bad"}]
        """;

    /// <summary>A listing in which the final stable release wins.</summary>
    private const string StableListing = """
        [{"draft":false,"tag_name":"v2.0.0-preview.10"},
         {"draft":false,"tag_name":"v2.0.0","prerelease":false}]
        """;

    /// <summary>The public listing size limit.</summary>
    private const int MaxListingSize = 1024 * 1024;

    /// <summary>Only safe versions in the selected channel are accepted.</summary>
    /// <param name="version">The bare version.</param>
    /// <param name="preview">Whether previews are allowed.</param>
    /// <param name="expected">Whether the version qualifies.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("1.2.3", false, true)]
    [Arguments(PreviewVersion, false, false)]
    [Arguments(PreviewVersion, true, true)]
    [Arguments("1.2.3+build.4", false, true)]
    [Arguments("1.2.3-../../outside", true, false)]
    [Arguments("1.2.3-%2Foutside", true, false)]
    [Arguments("1.2.3-", true, false)]
    [Arguments("1.2.3-preview..4", true, false)]
    [Arguments("1.2.3+", true, false)]
    [Arguments("v1.2.3", true, false)]
    internal async Task VersionsRespectChannel(string version, bool preview, bool expected) =>
        await Assert.That(ReleaseSource.IsAllowed(version, preview)).IsEqualTo(expected);

    /// <summary>The default overload never queries previews or returns a prerelease.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DefaultDiscoveryStaysStable()
    {
        var source = new ReleaseSource(
            string.Empty,
            static (_, _) => Task.FromResult<Uri?>(new("https://github.com/ChrisPulman/AgentGrid/releases/tag/v2.0.0-preview.1")),
            static (_, _) => throw new InvalidOperationException("Stable discovery must not read previews."),
            UpdateTrust.BuiltIn);
        await Assert.That(await source.FindLatestAsync(CancellationToken.None)).IsEmpty();
    }

    /// <summary>Preview discovery chooses the newest semantic version and ignores drafts and unsafe tags.</summary>
    /// <param name="listing">The GitHub response.</param>
    /// <param name="expected">The newest eligible version.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(PreviewListing, "2.0.0-preview.10")]
    [Arguments(StableListing, "2.0.0")]
    [Arguments("""[{"draft":true,"tag_name":"v2.0.0"},{"tag_name":"v3.0.0"}]""", "")]
    [Arguments("[]", "")]
    internal async Task PreviewDiscoveryOrdersPublicVersions(string listing, string expected)
    {
        Uri? requested = null;
        var bounded = false;
        var source = new ReleaseSource(
            string.Empty,
            static (_, _) => throw new InvalidOperationException("Preview discovery must read the public listing."),
            (address, token) =>
            {
                requested = address;
                bounded = token.CanBeCanceled;
                return Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes(listing)));
            },
            UpdateTrust.BuiltIn);
        await Assert.That(await source.FindLatestAsync(true, CancellationToken.None)).IsEqualTo(expected);
        await Assert.That(requested).IsEqualTo(ReleaseSource.Releases);
        await Assert.That(bounded).IsTrue();
    }

    /// <summary>Malformed and oversized public listings fail before any package is loaded.</summary>
    /// <param name="oversized">Whether to exceed the response bound.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task PreviewListingIsBounded(bool oversized)
    {
        var listing = oversized ? new string(' ', MaxListingSize + 1) : "{";
        var source = new ReleaseSource(
            string.Empty,
            static (_, _) => Task.FromResult<Uri?>(null),
            (_, _) => Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes(listing))),
            UpdateTrust.BuiltIn);
        await Assert.That(async () => await source.FindLatestAsync(true, CancellationToken.None)).Throws<InvalidDataException>();
    }
}
