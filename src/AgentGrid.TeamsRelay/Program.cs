// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.TeamsRelay;

const int MaximumBodyBytes = 262_144;

const int MaximumJsonDepth = 32;

const int ConnectorTimeoutSeconds = 30;

var builder = WebApplication.CreateBuilder(args);

_ = builder.WebHost.ConfigureKestrel(static server => server.Limits.MaxRequestBodySize = MaximumBodyBytes);

_ = builder.Services.AddSingleton(TeamsOptions.Read(builder.Configuration));

_ = builder.Services.AddSingleton<TeamsAuthentication>();

_ = builder.Services.AddSingleton<ITeamsSender, TeamsSender>();

_ = builder.Services.AddSingleton(TimeProvider.System);

_ = builder.Services.AddSingleton<TeamsMailbox>();

_ = builder.Services.AddHttpClient("teams-connector", static client => client.Timeout = TimeSpan.FromSeconds(ConnectorTimeoutSeconds))
    .ConfigurePrimaryHttpMessageHandler(static () => new HttpClientHandler { AllowAutoRedirect = false });

var app = builder.Build();

_ = app.MapGet("/health", static () => TypedResults.Ok());

TeamsMasterApi.Map(app);

_ = app.MapPost("/api/messages", static async Task<IResult> (HttpContext context, TeamsOptions options, TeamsAuthentication authentication, TeamsMailbox mailbox) =>
{
    try
    {
        // The stream limit also applies to chunked bodies and hosts other than Kestrel.
        var body = new byte[MaximumBodyBytes + 1];
        var length = 0;
        while (length < body.Length)
        {
            var read = await context.Request.Body.ReadAsync(body.AsMemory(length), context.RequestAborted).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            length += read;
        }

        if (length == body.Length)
        {
            return TypedResults.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        using var json = JsonDocument.Parse(body.AsMemory(0, length), new JsonDocumentOptions { MaxDepth = MaximumJsonDepth });
        var serviceUrl = TeamsActivityParser.String(json.RootElement, "serviceUrl");
        if (!await authentication.ValidateAsync(context.Request.Headers.Authorization.ToString(), serviceUrl, context.RequestAborted).ConfigureAwait(false))
        {
            return TypedResults.Unauthorized();
        }

        if (!TeamsActivityParser.TryParse(json.RootElement, options, out var inbound, out var address))
        {
            return TeamsActivityParser.IsLifecycle(json.RootElement, options) ? (IResult)TypedResults.Ok() : TypedResults.BadRequest();
        }

        return mailbox.TryPost(inbound!, address!) ? (IResult)TypedResults.Ok() : TypedResults.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
    catch (JsonException)
    {
        return TypedResults.BadRequest();
    }
});

await app.RunAsync().ConfigureAwait(false);
