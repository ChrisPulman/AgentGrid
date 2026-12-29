// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Teams;
using Microsoft.Identity.Client;

namespace AgentGrid.TeamsRelay;

/// <summary>Sends progress replies and approval cards through the Teams Connector.</summary>
internal sealed class TeamsSender : ITeamsSender
{
    /// <summary>The redirect-disabled Connector transport.</summary>
    private readonly HttpClient _http;

    /// <summary>The tenant-bound confidential application.</summary>
    private readonly IConfidentialClientApplication _identity;

    /// <summary>Initializes a new instance of the <see cref="TeamsSender"/> class.</summary>
    /// <param name="options">The bot application identity.</param>
    /// <param name="clients">The configured HTTP transports.</param>
    public TeamsSender(TeamsOptions options, IHttpClientFactory clients)
    {
        _http = clients.CreateClient("teams-connector");
        _identity = ConfidentialClientApplicationBuilder.Create(options.AppId.ToString())
            .WithAuthority(AzureCloudInstance.AzurePublic, options.TenantId)
            .WithClientSecret(options.AppSecret)
            .Build();
    }

    /// <summary>Sends a reply only to a previously authenticated route.</summary>
    /// <param name="address">The authenticated reply route.</param>
    /// <param name="reply">The progress text or approval card.</param>
    /// <param name="token">The operation cancellation.</param>
    /// <returns>The send operation.</returns>
    /// <exception cref="InvalidOperationException">The route has an untrusted destination.</exception>
    public async Task SendAsync(TeamsAddress address, TeamsReply reply, CancellationToken token)
    {
        if (!TeamsServiceUrl.IsAllowed(address.ServiceUrl))
        {
            throw new InvalidOperationException("Untrusted Teams Connector destination.");
        }

        var access = await _identity.AcquireTokenForClient(["https://api.botframework.com/.default"]).ExecuteAsync(token).ConfigureAwait(false);
        var url = $"{address.ServiceUrl.TrimEnd('/')}/v3/conversations/{Uri.EscapeDataString(address.Conversation)}/activities/{Uri.EscapeDataString(address.Activity)}";
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Authorization = new("Bearer", access.AccessToken);
        request.Content = JsonContent.Create(CreateActivity(address, reply));
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();
    }

    /// <summary>Builds a plain-text activity with optional Adaptive Card actions.</summary>
    /// <param name="address">The authenticated reply route.</param>
    /// <param name="reply">The reply content.</param>
    /// <returns>The serialized activity.</returns>
    internal static JsonElement CreateActivity(TeamsAddress address, TeamsReply reply)
    {
        object[] attachments = reply.Approval.Length == 0
            ? []
            : [
            new
            {
                contentType = "application/vnd.microsoft.card.adaptive",
                content = new
                {
                    type = "AdaptiveCard",
                    version = "1.4",
                    body = new[]
                    {
                        new
                        {
                            type = "RichTextBlock",
                            inlines = new[] { new { type = "TextRun", text = reply.Detail.Length == 0 ? reply.Text : reply.Detail } },
                        },
                    },
                    actions = new[]
                    {
                        new { type = "Action.Submit", title = "Approve", data = new { action = "approve", approval = reply.Approval } },
                        new { type = "Action.Submit", title = "Deny", data = new { action = "deny", approval = reply.Approval } },
                    },
                },
            },
        ];

        return JsonSerializer.SerializeToElement(new
        {
            type = "message",
            text = reply.Text,
            textFormat = "plain",
            replyToId = address.Activity,
            from = new { id = address.BotId },
            conversation = new { id = address.Conversation },
            attachments,
        });
    }
}
