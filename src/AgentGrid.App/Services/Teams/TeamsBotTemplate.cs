// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.App.Services.Teams;

/// <summary>Creates an Azure resource group template for an existing single-tenant bot application.</summary>
internal static class TeamsBotTemplate
{
    /// <summary>Resource name property.</summary>
    private const string NameProperty = "name";

    /// <summary>Resource properties property.</summary>
    private const string PropertiesProperty = "properties";

    /// <summary>Builds a template without deploying it or including credentials.</summary>
    /// <param name="appId">Existing Entra application identity.</param>
    /// <param name="tenantId">Application tenant identity.</param>
    /// <param name="relay">Root HTTPS address of the relay.</param>
    /// <returns>A UTF-8 ARM template.</returns>
    /// <exception cref="ArgumentException">An identity or relay address is invalid.</exception>
    /// <exception cref="ArgumentNullException">The relay address is null.</exception>
    internal static byte[] Build(Guid appId, Guid tenantId, Uri relay)
    {
        ArgumentNullException.ThrowIfNull(relay);
        if (appId == Guid.Empty || tenantId == Guid.Empty)
        {
            throw new ArgumentException("Application and tenant identifiers are required.");
        }

        if (!relay.IsAbsoluteUri || relay.Scheme != Uri.UriSchemeHttps || relay.Host.Length == 0
            || relay.UserInfo.Length != 0 || relay.Query.Length != 0 || relay.Fragment.Length != 0 || relay.AbsolutePath != "/")
        {
            throw new ArgumentException("The relay must be a root HTTPS address without credentials, query or fragment.", nameof(relay));
        }

        var name = $"agentgrid-{Guid.NewGuid():N}";
        var endpoint = new Uri(relay, "/api/messages").AbsoluteUri;
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteString("$schema", "https://schema.management.azure.com/schemas/2019-04-01/deploymentTemplate.json#");
            json.WriteString("contentVersion", "1.0.0.0");
            json.WriteStartArray("resources");
            json.WriteStartObject();
            json.WriteString("type", "Microsoft.BotService/botServices");
            json.WriteString("apiVersion", "2022-09-15");
            json.WriteString(NameProperty, name);
            json.WriteString("location", "global");
            json.WriteString("kind", "azurebot");
            json.WriteStartObject("sku");
            json.WriteString(NameProperty, "F0");
            json.WriteEndObject();
            json.WriteStartObject(PropertiesProperty);
            json.WriteString("displayName", name);
            json.WriteString("endpoint", endpoint);
            json.WriteString("msaAppId", appId);
            json.WriteString("msaAppType", "SingleTenant");
            json.WriteString("msaAppTenantId", tenantId);
            json.WriteEndObject();
            json.WriteEndObject();
            json.WriteStartObject();
            json.WriteString("type", "Microsoft.BotService/botServices/channels");
            json.WriteString("apiVersion", "2022-09-15");
            json.WriteString(NameProperty, $"{name}/MsTeamsChannel");
            json.WriteString("location", "global");
            json.WriteStartArray("dependsOn");
            json.WriteStringValue($"[resourceId('Microsoft.BotService/botServices', '{name}')]");
            json.WriteEndArray();
            json.WriteStartObject(PropertiesProperty);
            json.WriteString("channelName", "MsTeamsChannel");
            json.WriteStartObject(PropertiesProperty);
            json.WriteBoolean("isEnabled", true);
            json.WriteEndObject();
            json.WriteEndObject();
            json.WriteEndObject();
            json.WriteEndArray();
            json.WriteEndObject();
        }

        return stream.ToArray();
    }
}
