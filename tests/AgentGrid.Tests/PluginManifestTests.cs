// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Plugins;

namespace AgentGrid.Tests;

/// <summary>Checks the untrusted declarative plugin schema.</summary>
internal sealed class PluginManifestTests
{
    /// <summary>A minimal plugin has empty absent contributions and derived permissions.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task MinimalManifestParses()
    {
        var manifest = PluginManifest.Parse(Create("\"panel\":\"Hello\""));
        await Assert.That(manifest.Id).IsEqualTo("acme.demo");
        await Assert.That(manifest.Author).IsEqualTo("acme");
        await Assert.That(manifest.Version).IsEqualTo("1.0.0");
        await Assert.That(manifest.Name).IsEqualTo("Demo");
        await Assert.That(manifest.Panel).IsEqualTo("Hello");
        await Assert.That(manifest.Accent).IsEqualTo(string.Empty);
        await Assert.That(manifest.Extension).IsEqualTo(string.Empty);
        await Assert.That(manifest.Language).IsEqualTo(string.Empty);
        await Assert.That(manifest.Snippet).IsEqualTo(string.Empty);
        await Assert.That(string.Join(',', manifest.Permissions)).IsEqualTo("panel");
    }

    /// <summary>All declarative contributions disclose their capabilities.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task ContributionsDerivePermissions()
    {
        var manifest = PluginManifest.Parse(Create("\"panel\":\"Info\",\"accent\":\"#aA12fF\",\"extension\":\".demo\",\"language\":\"Demo\",\"snippet\":\"one\\n\\ttwo\""));
        await Assert.That(string.Join(',', manifest.Permissions)).IsEqualTo("panel,theme,language,editor");
        await Assert.That(manifest.Snippet).IsEqualTo("one\n\ttwo");
    }

    /// <summary>Malformed root values cannot become manifests.</summary>
    /// <param name="json">An invalid manifest document.</param>
    /// <returns>The test operation.</returns>
    [Test]
    [Arguments("")]
    [Arguments(" ")]
    [Arguments("{")]
    [Arguments("[]")]
    [Arguments("null")]
    [Arguments("{}")]
    internal async Task InvalidDocumentsAreRejected(string json) =>
        await Assert.That(() => PluginManifest.Parse(json)).Throws<InvalidDataException>();

    /// <summary>Unknown members, invalid relationships and ambiguous values are rejected.</summary>
    /// <param name="contributions">The invalid contribution properties.</param>
    /// <returns>The test operation.</returns>
    [Test]
    [Arguments("\"entryPoint\":\"evil.dll\"")]
    [Arguments("\"panel\":\"ok\",\"command\":\"exec\"")]
    [Arguments("\"panel\":\"one\",\"panel\":\"two\"")]
    [Arguments("\"panel\":null")]
    [Arguments("\"panel\":123")]
    [Arguments("\"panel\":{}")]
    [Arguments("\"panel\":\"\"")]
    [Arguments("\"panel\":\"line\\nline\"")]
    [Arguments("\"panel\":\"bad\\u001b\"")]
    [Arguments("\"panel\":\"bad\\u202e\"")]
    [Arguments("\"panel\":\"bad\\u2066\"")]
    [Arguments("\"panel\":\"bad\\u200b\"")]
    [Arguments("\"accent\":\"red\"")]
    [Arguments("\"accent\":\"#fff\"")]
    [Arguments("\"extension\":\".demo\"")]
    [Arguments("\"language\":\"Demo\"")]
    [Arguments("\"snippet\":\"insert\"")]
    [Arguments("\"language\":\"Demo\",\"extension\":\"../bad\"")]
    [Arguments("\"language\":\"Demo\",\"extension\":\".a.b\"")]
    [Arguments("\"panel\":\"ok\",\"permissions\":[\"exec\"]")]
    internal async Task InvalidContributionsAreRejected(string contributions) =>
        await Assert.That(() => PluginManifest.Parse(Create(contributions))).Throws<InvalidDataException>();

    /// <summary>Publisher identity and API version have canonical, explicit formats.</summary>
    /// <param name="oldValue">The canonical property to replace.</param>
    /// <param name="newValue">An invalid replacement.</param>
    /// <returns>The test operation.</returns>
    [Test]
    [Arguments("\"apiVersion\":1", "\"apiVersion\":1.0")]
    [Arguments("\"apiVersion\":1", "\"apiVersion\":1e0")]
    [Arguments("\"apiVersion\":1", "\"apiVersion\":2")]
    [Arguments("\"apiVersion\":1", "\"apiVersion\":\"1\"")]
    [Arguments("acme.demo", "other.demo")]
    [Arguments("acme.demo", "acme.Demo")]
    [Arguments("acme.demo", "acme..demo")]
    [Arguments("acme.demo", "acme.-demo")]
    [Arguments("\"author\":\"acme\"", "\"author\":\"Acme\"")]
    [Arguments("1.0.0", "01.0.0")]
    [Arguments("1.0.0", "1.0")]
    [Arguments("1.0.0", "1.0.0-preview")]
    [Arguments("\"name\":\"Demo\"", "\"name\":\" \"")]
    internal async Task InvalidIdentityIsRejected(string oldValue, string newValue)
    {
        var json = Create("\"panel\":\"ok\"").Replace(oldValue, newValue, StringComparison.Ordinal);
        await Assert.That(() => PluginManifest.Parse(json)).Throws<InvalidDataException>();
    }

    /// <summary>Untrusted text has both document and contribution size limits.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task LargeInputsAreRejected()
    {
        const int excessiveDocumentLength = 32_769;
        const int excessivePanelLength = 2_049;
        const int excessiveSnippetLength = 8_193;
        await Assert.That(static () => PluginManifest.Parse(new(' ', excessiveDocumentLength))).Throws<InvalidDataException>();
        await Assert.That(static () => PluginManifest.Parse(Create($"\"panel\":\"{new string('x', excessivePanelLength)}\""))).Throws<InvalidDataException>();
        await Assert.That(static () => PluginManifest.Parse(Create($"\"extension\":\".demo\",\"snippet\":\"{new string('x', excessiveSnippetLength)}\"")))
            .Throws<InvalidDataException>();
    }

    /// <summary>Creates the required manifest identity around test contributions.</summary>
    /// <param name="contributions">Contribution JSON properties.</param>
    /// <returns>A complete manifest document.</returns>
    private static string Create(string contributions) =>
        $"{{\"apiVersion\":1,\"id\":\"acme.demo\",\"author\":\"acme\",\"version\":\"1.0.0\",\"name\":\"Demo\",{contributions}}}";
}
