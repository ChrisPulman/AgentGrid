// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.App.Services.Teams;

namespace AgentGrid.Tests;

/// <summary>Checks generated Azure Bot templates and their inputs.</summary>
internal sealed class TeamsBotTemplateTests
{
    /// <summary>Both resources appear in the generated template.</summary>
    private const int ResourceCount = 2;

    /// <summary>Resource list property.</summary>
    private const string ResourcesProperty = "resources";

    /// <summary>Resource name property.</summary>
    private const string NameProperty = "name";

    /// <summary>Resource properties property.</summary>
    private const string PropertiesProperty = "properties";

    /// <summary>Valid relay root.</summary>
    private const string RelayUrl = "https://relay.example.com/";

    /// <summary>Valid input produces an F0 single-tenant bot and enabled Teams channel.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task BuildCreatesBotAndTeamsChannel()
    {
        var app = Guid.NewGuid();
        var tenant = Guid.NewGuid();
        var bytes = TeamsBotTemplate.Build(app, tenant, new(RelayUrl));
        using var document = JsonDocument.Parse(bytes);
        var root = document.RootElement;
        var resources = root.GetProperty(ResourcesProperty);
        await Assert.That(resources.GetArrayLength()).IsEqualTo(ResourceCount);
        var bot = resources[0];
        var channel = resources[1];
        var name = bot.GetProperty(NameProperty).GetString();
        var properties = bot.GetProperty(PropertiesProperty);
        await Assert.That(root.GetProperty("$schema").GetString()).IsEqualTo("https://schema.management.azure.com/schemas/2019-04-01/deploymentTemplate.json#");
        await Assert.That(bot.GetProperty("type").GetString()).IsEqualTo("Microsoft.BotService/botServices");
        await Assert.That(bot.GetProperty("apiVersion").GetString()).IsEqualTo("2022-09-15");
        await Assert.That(bot.GetProperty("sku").GetProperty(NameProperty).GetString()).IsEqualTo("F0");
        await Assert.That(properties.GetProperty("msaAppId").GetGuid()).IsEqualTo(app);
        await Assert.That(properties.GetProperty("msaAppTenantId").GetGuid()).IsEqualTo(tenant);
        await Assert.That(properties.GetProperty("msaAppType").GetString()).IsEqualTo("SingleTenant");
        await Assert.That(properties.GetProperty("endpoint").GetString()).IsEqualTo("https://relay.example.com/api/messages");
        await Assert.That(properties.TryGetProperty("appPassword", out _)).IsFalse();
        await Assert.That(channel.GetProperty("type").GetString()).IsEqualTo("Microsoft.BotService/botServices/channels");
        await Assert.That(channel.GetProperty(NameProperty).GetString()).IsEqualTo($"{name}/MsTeamsChannel");
        await Assert.That(channel.GetProperty("dependsOn")[0].GetString()).IsEqualTo($"[resourceId('Microsoft.BotService/botServices', '{name}')]");
        await Assert.That(channel.GetProperty(PropertiesProperty).GetProperty("channelName").GetString()).IsEqualTo("MsTeamsChannel");
        await Assert.That(channel.GetProperty(PropertiesProperty).GetProperty(PropertiesProperty).GetProperty("isEnabled").GetBoolean()).IsTrue();
    }

    /// <summary>Each generated template has a fresh resource name.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task BuildUsesDistinctNames()
    {
        var app = Guid.NewGuid();
        var tenant = Guid.NewGuid();
        var relay = new Uri(RelayUrl);
        using var first = JsonDocument.Parse(TeamsBotTemplate.Build(app, tenant, relay));
        using var second = JsonDocument.Parse(TeamsBotTemplate.Build(app, tenant, relay));
        var name = first.RootElement.GetProperty(ResourcesProperty)[0].GetProperty(NameProperty).GetString();
        var other = second.RootElement.GetProperty(ResourcesProperty)[0].GetProperty(NameProperty).GetString();
        await Assert.That(name).IsNotEqualTo(other);
    }

    /// <summary>Empty identities and a missing relay cannot produce a template.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task BuildRejectsMissingValues()
    {
        var app = Guid.NewGuid();
        var tenant = Guid.NewGuid();
        var relay = new Uri(RelayUrl);
        await Assert.That(() => TeamsBotTemplate.Build(Guid.Empty, tenant, relay)).Throws<ArgumentException>();
        await Assert.That(() => TeamsBotTemplate.Build(app, Guid.Empty, relay)).Throws<ArgumentException>();
        await Assert.That(() => TeamsBotTemplate.Build(app, tenant, null!)).Throws<ArgumentNullException>();
    }

    /// <summary>Only root HTTPS relay URLs without extra components are accepted.</summary>
    /// <param name="value">Invalid relay address.</param>
    /// <returns>The test operation.</returns>
    [Test]
    [Arguments("http://relay.example.com/")]
    [Arguments("https://user:password@relay.example.com/")]
    [Arguments("https://relay.example.com/path")]
    [Arguments("https://relay.example.com/?key=secret")]
    [Arguments("https://relay.example.com/#fragment")]
    [Arguments("relative/path")]
    internal async Task BuildRejectsInvalidRelay(string value)
    {
        var relay = new Uri(value, UriKind.RelativeOrAbsolute);
        await Assert.That(() => TeamsBotTemplate.Build(Guid.NewGuid(), Guid.NewGuid(), relay)).Throws<ArgumentException>();
    }
}
