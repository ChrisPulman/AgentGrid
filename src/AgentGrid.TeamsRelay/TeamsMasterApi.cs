// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Teams;

namespace AgentGrid.TeamsRelay;

/// <summary>Authorizes the outbound Master connection separately from the Bot Connector.</summary>
internal static class TeamsMasterApi
{
    /// <summary>Minimum Master credential length.</summary>
    private const int MinimumKey = 32;

    /// <summary>Maximum outbound JSON size in bytes.</summary>
    private const int MaximumBody = 128 * 1024;

    /// <summary>Maximum characters of status or result.</summary>
    private const int TextLimit = 12_000;

    /// <summary>Maximum characters describing a permission.</summary>
    private const int DetailLimit = 2_000;

    /// <summary>Maximum ticket length.</summary>
    private const int TicketLimit = 64;

    /// <summary>Master API routes.</summary>
    /// <param name="app">Relay application.</param>
    /// <exception cref="InvalidOperationException">The relay key is invalid.</exception>
    internal static void Map(WebApplication app)
    {
        var key = app.Configuration["Teams:MasterKey"];
        if (key is null || key.Length < MinimumKey || !ValidKey(key))
        {
            throw new InvalidOperationException("Configure Teams:MasterKey with a random secret of at least 32 characters.");
        }

        var expected = SHA256.HashData(Encoding.UTF8.GetBytes($"Bearer {key}"));
        _ = app.MapPost("/master/setup", (HttpContext context, TeamsOptions options) => Setup(context, options, expected));
        var group = app.MapGroup("/master");
        _ = group.AddEndpointFilter(async (context, next) =>
        {
            var headers = context.HttpContext.Request.Headers;
            if (!Authorized(headers.Authorization.ToString(), expected) || !Guid.TryParseExact(headers["X-AgentGrid-Session"], "N", out var session) || session == Guid.Empty)
            {
                return TypedResults.Unauthorized();
            }

            context.HttpContext.Items[typeof(TeamsMailbox)] = session;
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context).ConfigureAwait(false);
        });
        _ = group.MapPost("/poll", Poll);
        _ = group.MapPost("/reply", ReplyAsync);
        _ = group.MapPost("/disconnect", Disconnect);
    }

    /// <summary>Checks the bearer digest in constant time.</summary>
    /// <param name="authorization">Authorization header.</param>
    /// <param name="expected">Configured digest.</param>
    /// <returns>Whether credentials match.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static bool Authorized(string authorization, byte[] expected) =>
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(authorization)), expected);

    /// <summary>Returns the public application identity without taking a Master session lease.</summary>
    /// <param name="context">The HTTP request carrying the Master credential.</param>
    /// <param name="options">The configured bot application identity.</param>
    /// <param name="expected">The configured Master authorization digest.</param>
    /// <returns>The nonsecret setup identity or an authentication failure.</returns>
    internal static IResult Setup(HttpContext context, TeamsOptions options, byte[] expected)
    {
        context.Response.Headers.CacheControl = "no-store";
        return Authorized(context.Request.Headers.Authorization.ToString(), expected)
            ? TypedResults.Ok(new { tenantId = options.TenantId, appId = options.AppId })
            : TypedResults.Unauthorized();
    }

    /// <summary>Retrieves a fresh command.</summary>
    /// <param name="context">HTTP request.</param>
    /// <param name="mailbox">Active session.</param>
    /// <returns>Next command or idle response.</returns>
    internal static IResult Poll(HttpContext context, TeamsMailbox mailbox)
    {
        if (!mailbox.Poll(Session(context), out var delivery))
        {
            return TypedResults.Conflict();
        }

        return delivery is null ? TypedResults.NoContent() : TypedResults.Json(delivery, TeamsJson.Default.TeamsDelivery);
    }

    /// <summary>Revokes a session.</summary>
    /// <param name="context">HTTP request.</param>
    /// <param name="mailbox">Active session.</param>
    /// <returns>Disconnect acknowledgment.</returns>
    internal static IResult Disconnect(HttpContext context, TeamsMailbox mailbox)
    {
        mailbox.Disconnect(Session(context));
        return TypedResults.NoContent();
    }

    /// <summary>Sends a reply only to a verified address.</summary>
    /// <param name="context">HTTP request.</param>
    /// <param name="mailbox">Session routes.</param>
    /// <param name="sender">Bot client.</param>
    /// <param name="token">Request lifetime.</param>
    /// <returns>Delivery outcome.</returns>
    internal static async Task<IResult> ReplyAsync(HttpContext context, TeamsMailbox mailbox, ITeamsSender sender, CancellationToken token)
    {
        if (context.Request.ContentLength is not (> 0 and <= MaximumBody) || !context.Request.HasJsonContentType())
        {
            return TypedResults.BadRequest();
        }

        try
        {
            var outbound = await JsonSerializer.DeserializeAsync(context.Request.Body, TeamsJson.Default.TeamsOutbound, token).ConfigureAwait(false);
            if (outbound?.Reply is not { Text.Length: > 0 and <= TextLimit, Detail.Length: <= DetailLimit, Approval.Length: <= TicketLimit })
            {
                return TypedResults.BadRequest();
            }

            var address = mailbox.Find(Session(context), outbound.Route);
            if (address is null)
            {
                return TypedResults.NotFound();
            }

            await sender.SendAsync(address, outbound.Reply, token).ConfigureAwait(false);
            return TypedResults.NoContent();
        }
        catch (JsonException)
        {
            return TypedResults.BadRequest();
        }
        catch (HttpRequestException)
        {
            return TypedResults.StatusCode(StatusCodes.Status502BadGateway);
        }
    }

    /// <summary>Gets the session from validated headers.</summary>
    /// <param name="context">HTTP request.</param>
    /// <returns>Master session identifier.</returns>
    private static Guid Session(HttpContext context) => (Guid)context.Items[typeof(TeamsMailbox)]!;

    /// <summary>Requires printable ASCII bearer credentials.</summary>
    /// <param name="value">Configured credential.</param>
    /// <returns>Whether the key can be sent in a header.</returns>
    private static bool ValidKey(string value)
    {
        foreach (var c in value)
        {
            if (!char.IsAscii(c) || char.IsWhiteSpace(c) || char.IsControl(c))
            {
                return false;
            }
        }

        return true;
    }
}
