// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using AgentGrid.App.Plugins;

namespace AgentGrid.Tests;

/// <summary>Checks local team catalog pins and manifest integrity.</summary>
internal sealed class PluginCatalogTests
{
    /// <summary>The curated test identity.</summary>
    private const string PluginId = "team.tool";

    /// <summary>A catalog size exceeding the byte limit.</summary>
    private const int OversizedBytes = 262_145;

    /// <summary>A catalog count exceeding the entry limit.</summary>
    private const int OversizedEntries = 257;

    /// <summary>A complete immutable commit pin.</summary>
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";

    /// <summary>A complete digest pin.</summary>
    private const string Digest = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    /// <summary>Reads a locally curated pin without network access.</summary>
    /// <returns>The parsed pin checks.</returns>
    [Test]
    internal async Task ReadsExactCatalog()
    {
        var entries = PluginCatalog.Parse($"[{Entry()}]");
        await Assert.That(entries).HasSingleItem();
        await Assert.That(entries[0]).IsEqualTo(new(PluginId, "Team", "https://example.com/team/tool.git", Commit, Digest));
        await Assert.That(PluginCatalog.Parse("[]")).IsEmpty();
    }

    /// <summary>Rejects malformed or ambiguous catalog structures.</summary>
    /// <param name="json">The invalid catalog.</param>
    /// <returns>The rejection check.</returns>
    [Test]
    [Arguments("")]
    [Arguments("null")]
    [Arguments("{}")]
    [Arguments("[null]")]
    [Arguments("[{}]")]
    [Arguments("[1]")]
    [Arguments("[{")]
    internal async Task RejectsMalformedCatalog(string json) => await Assert.ThrowsAsync<InvalidDataException>(() => Task.Run(() => PluginCatalog.Parse(json)));

    /// <summary>Rejects altered fields and unsafe sources.</summary>
    /// <param name="original">The valid field text.</param>
    /// <param name="replacement">The invalid replacement.</param>
    /// <returns>The rejection check.</returns>
    [Test]
    [Arguments("\"id\":", "\"Id\":")]
    [Arguments("\"id\":", "\"extra\":\"x\",\"id\":")]
    [Arguments("\"id\":", "\"id\":\"other\",\"id\":")]
    [Arguments("\"Team\"", "null")]
    [Arguments("\"Team\"", "\" Team\"")]
    [Arguments("https://example.com/team/tool.git", "http://example.com/tool")]
    [Arguments("https://example.com/team/tool.git", "https://user:secret@example.com/tool")]
    [Arguments("https://example.com/team/tool.git", "https://example.com/tool?secret=x")]
    [Arguments("https://example.com/team/tool.git", "https://example.com/tool#fragment")]
    [Arguments(Commit, "main")]
    [Arguments(Digest, "abcd")]
    internal async Task RejectsInvalidFields(string original, string replacement)
    {
        var json = $"[{Entry().Replace(original, replacement, StringComparison.Ordinal)}]";
        await Assert.ThrowsAsync<InvalidDataException>(() => Task.Run(() => PluginCatalog.Parse(json)));
    }

    /// <summary>Rejects duplicate identities and excessive input.</summary>
    /// <returns>The bounded parsing checks.</returns>
    [Test]
    internal async Task RejectsDuplicatesAndLimits()
    {
        await Assert.ThrowsAsync<InvalidDataException>(static () => Task.Run(static () => PluginCatalog.Parse($"[{Entry()},{Entry()}]")));
        await Assert.ThrowsAsync<InvalidDataException>(static () => Task.Run(static () => PluginCatalog.Parse(new(' ', OversizedBytes))));
        await Assert.ThrowsAsync<InvalidDataException>(static () => Task.Run(static () => PluginCatalog.Parse($"[{string.Join(',', Enumerable.Repeat(Entry(), OversizedEntries))}]")));
    }

    /// <summary>Binds exact UTF-8 text and publisher identity to a trusted pin.</summary>
    /// <returns>The integrity checks.</returns>
    [Test]
    internal async Task VerifiesExactManifestTextAndIdentity()
    {
        const string json = "{\"name\":\"é\"}";
        var hash = Convert.ToHexString(SHA256.HashData("{\"name\":\"é\"}"u8));
        var pin = new PluginCatalog(PluginId, "Team", "https://example.com/tool", Commit, hash);
        var manifest = new PluginManifest(PluginId, "Team", "1.0.0", "Tool", "Tool", "#123456", ".txt", "text", "hello");
        pin.Verify(json, manifest);
        await Assert.ThrowsAsync<InvalidDataException>(() => Task.Run(() => pin.Verify($"{json} ", manifest)));
        await Assert.ThrowsAsync<InvalidDataException>(() => Task.Run(() => pin.Verify(json, manifest with { Id = "other" })));
        await Assert.ThrowsAsync<InvalidDataException>(() => Task.Run(() => pin.Verify(json, manifest with { Author = "Other" })));
        await Assert.ThrowsAsync<InvalidDataException>(() => Task.Run(() => (pin with { Sha256 = "invalid" }).Verify(json, manifest)));
    }

    /// <summary>Builds a valid local catalog object.</summary>
    /// <returns>A strict JSON entry.</returns>
    private static string Entry() => $$"""{"id":"team.tool","author":"Team","url":"https://example.com/team/tool.git","commit":"{{Commit}}","sha256":"{{Digest}}"}""";
}
