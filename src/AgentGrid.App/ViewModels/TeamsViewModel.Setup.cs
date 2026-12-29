// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using AgentGrid.App.Services.Teams;

namespace AgentGrid.App.ViewModels;

/// <summary>Prepares installation files and checks the relay without granting access.</summary>
internal sealed partial class TeamsViewModel
{
    /// <summary>Number of random bytes in a new relay credential.</summary>
    private const int KeyBytes = 32;

    /// <summary>Gets or sets the registered application ID.</summary>
    public string BotId { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the publisher website.</summary>
    public string Website { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the privacy policy link.</summary>
    public string Privacy { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the terms link.</summary>
    public string Terms { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether setup can be changed.</summary>
    public bool Ready { get; private set => Set(ref field, value); } = true;

    /// <summary>Reports an installation result without including confidential data.</summary>
    /// <param name="message">Operator guidance.</param>
    internal void Report(string message) => Status = message;

    /// <summary>Generates a session credential only for a new relay.</summary>
    internal void GenerateKey()
    {
        if (Key.Length != 0 || Connected)
        {
            Status = "Clear the existing credential first. Generating a new one does not rotate a deployed relay.";
            return;
        }

        Key = Convert.ToHexString(RandomNumberGenerator.GetBytes(KeyBytes));
        Status = "Copy this credential to the relay’s Teams__MasterKey secret before connecting.";
    }

    /// <summary>Exports only the tenant and application identifiers to the relay project.</summary>
    /// <returns>Relay source archive.</returns>
    internal byte[] BuildKit()
    {
        _ = Guid.TryParse(Tenant, out var tenant);
        _ = Guid.TryParse(BotId, out var app);
        return TeamsRelayKit.Build(app, tenant);
    }

    /// <summary>Prepares a validated file in memory before the save dialog opens.</summary>
    /// <param name="bot">Build an Azure template instead of a Teams package.</param>
    /// <returns>File contents.</returns>
    /// <exception cref="ArgumentException">Incomplete setup fields.</exception>
    internal byte[] BuildFile(bool bot)
    {
        if (!Guid.TryParse(BotId, out var app) || app == Guid.Empty)
        {
            throw new ArgumentException("Enter the Entra application ID or check an existing relay first.");
        }

        if (!bot)
        {
            return TeamsPackage.Build(app, Website.Trim(), Privacy.Trim(), Terms.Trim());
        }

        if (!Guid.TryParse(Tenant, out var tenant) || tenant == Guid.Empty || !Uri.TryCreate($"{Url.TrimEnd('/')}/", UriKind.Absolute, out var relay))
        {
            throw new ArgumentException("Enter the tenant ID and HTTPS relay URL first.");
        }

        return TeamsBotTemplate.Build(app, tenant, relay);
    }

    /// <summary>Fills identity fields only when the signed-in account matches the current tenant.</summary>
    /// <param name="tenant">Directory ID.</param>
    /// <param name="user">Signed-in object ID.</param>
    internal void SetIdentity(Guid tenant, Guid user)
    {
        if (tenant == Guid.Empty || user == Guid.Empty)
        {
            Status = "No signed-in Azure CLI user found. Enter the tenant and user object IDs from Microsoft Entra.";
            return;
        }

        CheckTenant(tenant);
        Tenant = tenant.ToString();
        User = user.ToString();
        Status = "Azure account found. Review the user and choose project permissions below.";
    }

    /// <summary>Resolves a signed-in account or verifies a deployed relay.</summary>
    /// <param name="account">Use the local Azure CLI.</param>
    /// <returns>The lookup operation.</returns>
    internal async Task DiscoverAsync(bool account)
    {
        if (Connected || !Ready)
        {
            return;
        }

        Ready = false;
        Status = account ? "Looking up your Azure account…" : "Checking the relay credential…";
        try
        {
            if (account)
            {
                var identity = await TeamsIdentity.ReadAsync(CancellationToken.None);
                SetIdentity(identity.Tenant, identity.User);
            }
            else
            {
                var transport = new TeamsTransport(TeamsConnection.RelayAddress(Url.Trim(), Key), Key);
                using var response = await transport.PostAsync("master/setup", null, CancellationToken.None);
                await ReadSetupAsync(response);
            }
        }
        catch (ArgumentException error)
        {
            Status = error.Message;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException or JsonException or InvalidOperationException)
        {
            Status = "Setup check failed. Check your connection and confirm that your relay supports /master/setup.";
        }
        finally
        {
            Ready = true;
        }
    }

    /// <summary>Accepts only the expected directory and bot IDs.</summary>
    /// <param name="response">Authenticated relay reply.</param>
    /// <returns>The validation operation.</returns>
    /// <exception cref="ArgumentException">The relay identity conflicts with the setup.</exception>
    internal async Task ReadSetupAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            Status = response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                ? "Relay credential rejected. Check Teams__MasterKey."
                : "Could not verify the relay. Check the URL and relay version.";
            return;
        }

        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
        var tenant = ReadId(json.RootElement, "tenantId");
        var id = ReadId(json.RootElement, "appId");
        CheckTenant(tenant);
        if (BotId.Length > 0 && (!Guid.TryParse(BotId, out var previous) || previous != id))
        {
            throw new ArgumentException("The relay uses a different bot. Verify the application ID before continuing.");
        }

        Tenant = tenant.ToString();
        BotId = id.ToString();
        Status = "Relay verified. Tenant and bot IDs filled in. Choose project access before connecting.";
    }

    /// <summary>Reads one required identifier.</summary>
    /// <param name="root">Response.</param>
    /// <param name="name">Property name.</param>
    /// <returns>Nonempty identifier.</returns>
    /// <exception cref="JsonException">Missing or malformed identifier.</exception>
    private static Guid ReadId(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.TryGetGuid(out var id) && id != Guid.Empty ? id : throw new JsonException();

    /// <summary>Prevents an account lookup from silently switching directories.</summary>
    /// <param name="tenant">Discovered directory.</param>
    /// <exception cref="ArgumentException">The current directory differs.</exception>
    private void CheckTenant(Guid tenant)
    {
        if (Tenant.Length > 0 && (!Guid.TryParse(Tenant, out var previous) || previous != tenant))
        {
            throw new ArgumentException("The tenant IDs differ. Check the Azure account and relay before continuing.");
        }
    }
}
