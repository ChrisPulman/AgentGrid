// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text.Json;
using AgentGrid.TeamsRelay;
using Microsoft.AspNetCore.Http;

namespace AgentGrid.Tests;

/// <summary>Checks that automatic setup discloses only public identity to the authenticated Master.</summary>
internal sealed class TeamsSetupApiTests
{
    /// <summary>The fixture Master authorization value.</summary>
    private const string Authorization = "Bearer local-setup-fixture-credential-value";

    /// <summary>The fixture application credential, which must never leave setup.</summary>
    private const string AppSecret = "never-return-this-application-secret";

    /// <summary>The public setup response contains exactly two identity fields.</summary>
    private const int SetupFieldCount = 2;

    /// <summary>Setup accepts the shared Master credential without a session or lease.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReturnsOnlyPublicIdentityWithoutLease()
    {
        var options = new TeamsOptions(Guid.NewGuid(), Guid.NewGuid(), AppSecret);
        var context = new DefaultHttpContext();
        context.Request.Headers.Authorization = Authorization;
        var result = TeamsMasterApi.Setup(context, options, SHA256.HashData("Bearer local-setup-fixture-credential-value"u8));
        await Assert.That(((IStatusCodeHttpResult)result).StatusCode).IsEqualTo(StatusCodes.Status200OK);
        var json = JsonSerializer.SerializeToElement(((IValueHttpResult)result).Value);
        var fields = 0;
        foreach (var property in json.EnumerateObject())
        {
            await Assert.That(property.Name is "tenantId" or "appId").IsTrue();
            fields++;
        }

        await Assert.That(json.GetProperty("tenantId").GetGuid()).IsEqualTo(options.TenantId);
        await Assert.That(json.GetProperty("appId").GetGuid()).IsEqualTo(options.AppId);
        await Assert.That(fields).IsEqualTo(SetupFieldCount);
        await Assert.That(json.GetRawText()).DoesNotContain(AppSecret);
        await Assert.That(json.GetRawText()).DoesNotContain(Authorization);
        await Assert.That(context.Request.Headers.ContainsKey("X-AgentGrid-Session")).IsFalse();
        await Assert.That(context.Items.Count).IsEqualTo(0);
        await Assert.That(context.Response.Headers.CacheControl.ToString()).IsEqualTo("no-store");
    }

    /// <summary>Setup fails closed for absent, incorrect or malformed Master credentials.</summary>
    /// <param name="authorization">The supplied authorization header.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("Bearer incorrect")]
    [Arguments("Basic local-setup-fixture-credential-value")]
    internal async Task RejectsUnauthorizedSetup(string authorization)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers.Authorization = authorization;
        var options = new TeamsOptions(Guid.NewGuid(), Guid.NewGuid(), AppSecret);
        var result = TeamsMasterApi.Setup(context, options, SHA256.HashData("Bearer local-setup-fixture-credential-value"u8));
        await Assert.That(((IStatusCodeHttpResult)result).StatusCode).IsEqualTo(StatusCodes.Status401Unauthorized);
        await Assert.That(context.Items.Count).IsEqualTo(0);
        await Assert.That(context.Response.Headers.CacheControl.ToString()).IsEqualTo("no-store");
    }
}
