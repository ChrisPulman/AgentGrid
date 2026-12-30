// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;
using AgentGrid.Mobile.Client;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Verifies Android setup without contacting a Firebase service.</summary>
internal sealed class MobileFirebaseTests
{
    /// <summary>Checks the package match and keeps unrelated fields out of the local configuration.</summary>
    /// <returns>Import and rejection checks.</returns>
    [Test]
    internal async Task ImportClientOnly()
    {
        const string client = """
            {
              "project_info":{"project_id":"sample-project","project_number":"987654321"},
              "client":[
                {"client_info":{"android_client_info":{"package_name":"other.package"}}},
                {
                  "client_info":{"mobilesdk_app_id":"1:987654321:android:abcd","android_client_info":{"package_name":"com.chrispulman.agentgrid"}},
                  "api_key":[{"current_key":"example-key"}],
                  "unused":"ignore"
                }
              ]
            }
            """;
        using var phone = new TestFolder();
        await Assert.That(await ImportAsync(phone.Path, client)).IsEqualTo("sample-project");
        await Assert.That(await ImportAsync(phone.Path, client.Replace("com.chrispulman.agentgrid", "other.app", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(await ImportAsync(phone.Path, """{"type":"service_account","private_key":"never import"}""")).IsEmpty();
        await Assert.That(await ImportAsync(phone.Path, client.Replace("1:987654321:", "1:000:", StringComparison.Ordinal))).IsEmpty();
        await using var saved = FirebaseClientSettings.Open(phone.Path)!;
        using var options = await JsonDocument.ParseAsync(saved);
        var root = options.RootElement;
        await Assert.That(root.GetProperty("applicationId").GetString()).IsEqualTo("1:987654321:android:abcd");
        await Assert.That(root.GetProperty("apiKey").GetString()).IsEqualTo("example-key");
        await Assert.That(root.GetProperty("senderId").GetString()).IsEqualTo("987654321");
        await Assert.That(root.GetProperty("projectId").GetString()).IsEqualTo("sample-project");
        await Assert.That(root.TryGetProperty("unused", out _)).IsFalse();
    }

    /// <summary>Supplies an in-memory configuration file.</summary>
    /// <param name="folder">Temporary profile.</param>
    /// <param name="json">Selected content.</param>
    /// <returns>Imported project identifier.</returns>
    private static async Task<string> ImportAsync(string folder, string json)
    {
        await using var input = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return await FirebaseClientSettings.ImportAsync(input, folder, CancellationToken.None);
    }
}
