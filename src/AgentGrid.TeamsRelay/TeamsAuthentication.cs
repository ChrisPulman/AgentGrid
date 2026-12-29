// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace AgentGrid.TeamsRelay;

/// <summary>Validates the Bot Connector profile and Teams signing endorsements.</summary>
/// <param name="options">The configured bot identity.</param>
internal sealed class TeamsAuthentication(TeamsOptions options)
{
    /// <summary>The maximum encoded bearer token size.</summary>
    private const int MaximumTokenBytes = 32_768;

    /// <summary>The accepted clock difference in minutes.</summary>
    private const int ClockSkewMinutes = 5;

    /// <summary>The metadata refresh period in hours.</summary>
    private const int RefreshHours = 12;

    /// <summary>Cached trusted Microsoft metadata and signing keys.</summary>
    private readonly ConfigurationManager<OpenIdConnectConfiguration> _configuration = new(
        "https://login.botframework.com/v1/.well-known/openidconfiguration",
        new OpenIdConnectConfigurationRetriever(),
        new HttpDocumentRetriever { RequireHttps = true }) { AutomaticRefreshInterval = TimeSpan.FromHours(RefreshHours), };

    /// <summary>Verifies the signature, claims and channel endorsement.</summary>
    /// <param name="token">The encoded bearer token.</param>
    /// <param name="serviceUrl">The activity destination.</param>
    /// <param name="appId">The exact bot audience.</param>
    /// <param name="configuration">Trusted Microsoft metadata.</param>
    /// <returns>Whether the token is authorized for this activity.</returns>
    internal static bool Validate(string token, string serviceUrl, Guid appId, OpenIdConnectConfiguration configuration)
    {
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false, MaximumTokenSizeInBytes = MaximumTokenBytes };
        _ = handler.ValidateToken(
            token,
            new TokenValidationParameters
        {
            ValidIssuer = "https://api.botframework.com",
            ValidAudience = appId.ToString(),
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ClockSkew = TimeSpan.FromMinutes(ClockSkewMinutes),
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            IssuerSigningKeys = configuration.SigningKeys,
        },
            out var validated);

        if (validated is not JwtSecurityToken jwt || !TeamsServiceUrl.IsAllowed(serviceUrl))
        {
            return false;
        }

        var bound = false;
        foreach (var claim in jwt.Claims)
        {
            if (claim.Type.Equals("serviceurl", StringComparison.OrdinalIgnoreCase) && claim.Value == serviceUrl)
            {
                bound = true;
            }
        }

        if (!bound || configuration.JsonWebKeySet is null)
        {
            return false;
        }

        return Endorsed(jwt.SigningKey.KeyId, configuration.JsonWebKeySet);
    }

    /// <summary>Authenticates an incoming Teams activity.</summary>
    /// <param name="authorization">The authorization header.</param>
    /// <param name="serviceUrl">The activity destination.</param>
    /// <param name="cancellationToken">The request cancellation.</param>
    /// <returns>Whether authentication succeeded.</returns>
    internal async Task<bool> ValidateAsync(string authorization, string serviceUrl, CancellationToken cancellationToken)
    {
        if (!AuthenticationHeaderValue.TryParse(authorization, out var header)
            || !string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(header.Parameter) || !TeamsServiceUrl.IsAllowed(serviceUrl))
        {
            return false;
        }

        var configuration = await _configuration.GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return Validate(header.Parameter, serviceUrl, options.AppId, configuration);
        }
        catch (SecurityTokenSignatureKeyNotFoundException)
        {
            _configuration.RequestRefresh();
            return false;
        }
        catch (SecurityTokenException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Requires the signing key's Microsoft Teams channel endorsement.</summary>
    /// <param name="keyId">The validated signing key identifier.</param>
    /// <param name="keys">The trusted Microsoft key set.</param>
    /// <returns>Whether this signing key is endorsed for Teams.</returns>
    private static bool Endorsed(string keyId, JsonWebKeySet keys)
    {
        foreach (var key in keys.Keys)
        {
            if (key.Kid != keyId || !key.AdditionalData.TryGetValue("endorsements", out var endorsements))
            {
                continue;
            }

            var array = JsonSerializer.SerializeToElement(endorsements);
            if (array.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() == "msteams")
                {
                    return true;
                }
            }
        }

        return false;
    }
}
