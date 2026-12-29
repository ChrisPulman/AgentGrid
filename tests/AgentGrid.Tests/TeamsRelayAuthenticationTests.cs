// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using AgentGrid.TeamsRelay;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace AgentGrid.Tests;

/// <summary>Verifies Connector token acceptance against locally generated signing fixtures.</summary>
internal sealed class TeamsRelayAuthenticationTests
{
    /// <summary>The permitted Microsoft Connector issuer.</summary>
    private const string Issuer = "https://api.botframework.com";

    /// <summary>The signed destination.</summary>
    private const string ServiceUrl = "https://smba.trafficmanager.net/amer/";

    /// <summary>The signing fixture key size.</summary>
    private const int KeyBits = 2048;

    /// <summary>The token fixture validity interval.</summary>
    private const int ValidMinutes = 30;

    /// <summary>The token must meet every configured Connector boundary.</summary>
    /// <param name="variant">The fixture field to change.</param>
    /// <param name="expected">Whether the token is accepted.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("valid", true)]
    [Arguments("issuer", false)]
    [Arguments("audience", false)]
    [Arguments("service", false)]
    [Arguments("endorsement", false)]
    [Arguments("expired", false)]
    [Arguments("signature", false)]
    [Arguments("missingService", false)]
    [Arguments("missingEndorsement", false)]
    [Arguments("unsigned", false)]
    [Arguments("noExpiry", false)]
    internal async Task RequiresVerifiedConnectorClaims(string variant, bool expected)
    {
        using var rsa = RSA.Create(KeyBits);
        using var other = RSA.Create(KeyBits);
        var key = new RsaSecurityKey(rsa) { KeyId = "fixture" };
        var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(key);
        jwk.AdditionalData["endorsements"] = JsonSerializer.SerializeToElement(new[] { variant == "endorsement" ? "webchat" : "msteams" });
        if (variant == "missingEndorsement")
        {
            jwk.AdditionalData.Clear();
        }

        var configuration = new OpenIdConnectConfiguration { JsonWebKeySet = new() };
        configuration.JsonWebKeySet.Keys.Add(jwk);
        configuration.SigningKeys.Add(key);
        var app = Guid.NewGuid();
        var signingKey = variant == "signature" ? new RsaSecurityKey(other) { KeyId = "fixture" } : key;
        var token = CreateToken(variant, app, signingKey);
        var accepted = false;
        try
        {
            accepted = TeamsAuthentication.Validate(token, ServiceUrl, app, configuration);
        }
        catch (SecurityTokenException)
        {
            // Invalid signatures, issuer, audience and lifetime must all fail closed.
        }

        await Assert.That(accepted).IsEqualTo(expected);
    }

    /// <summary>Creates the selected local JWT fixture.</summary>
    /// <param name="variant">The fixture boundary to change.</param>
    /// <param name="app">The configured audience.</param>
    /// <param name="signingKey">The fixture signing key.</param>
    /// <returns>The encoded token.</returns>
    private static string CreateToken(string variant, Guid app, SecurityKey signingKey)
    {
        var now = TimeProvider.System.GetUtcNow().UtcDateTime;
        var token = new JwtSecurityToken(
            issuer: variant == "issuer" ? "https://untrusted.example" : Issuer,
            audience: variant == "audience" ? Guid.NewGuid().ToString() : app.ToString(),
            claims: variant == "missingService" ? [] : [new Claim("serviceurl", variant == "service" ? "https://untrusted.example/" : ServiceUrl)],
            notBefore: now.AddHours(-1),
            expires: variant == "noExpiry" ? null : now.AddMinutes(variant == "expired" ? -ValidMinutes : ValidMinutes),
            signingCredentials: variant == "unsigned" ? null : new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
