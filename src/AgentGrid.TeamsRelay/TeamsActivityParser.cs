// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Teams;

namespace AgentGrid.TeamsRelay;

/// <summary>Accepts tenant-bound personal messages, channel mentions and card decisions.</summary>
internal static class TeamsActivityParser
{
    /// <summary>The maximum activity or bot identifier length.</summary>
    private const int IdentifierLimit = 1024;

    /// <summary>The maximum conversation identifier length.</summary>
    private const int ConversationLimit = 2048;

    /// <summary>The maximum incoming command length.</summary>
    private const int TextLimit = 16_384;

    /// <summary>The maximum opaque approval identifier length.</summary>
    private const int ApprovalLimit = 256;

    /// <summary>Parses an activity after Connector authentication.</summary>
    /// <param name="activity">The received activity.</param>
    /// <param name="options">The expected tenant.</param>
    /// <param name="inbound">The tenant-bound command.</param>
    /// <param name="address">The reply route.</param>
    /// <returns>Whether the activity is supported and valid.</returns>
    internal static bool TryParse(JsonElement activity, TeamsOptions options, out TeamsInbound? inbound, out TeamsAddress? address)
    {
        inbound = null;
        address = null;
        if (!TryIdentity(activity, options, out var user))
        {
            return false;
        }

        var conversation = Property(activity, "conversation");
        var type = String(conversation, "conversationType");
        if (type is not ("personal" or "channel"))
        {
            return false;
        }

        var id = String(activity, "id");
        var conversationId = String(conversation, nameof(id));
        var bot = String(Property(activity, "recipient"), nameof(id));
        var serviceUrl = String(activity, "serviceUrl");
        if (!ValidRoute(id, conversationId, bot, serviceUrl))
        {
            return false;
        }

        var channel = type == "channel";
        var text = Command(activity, bot, channel);
        if (!Bounded(text, TextLimit))
        {
            return false;
        }

        var thread = Thread(activity, id);

        if (thread.Length > IdentifierLimit)
        {
            return false;
        }

        inbound = new(id, options.TenantId, user, conversationId, channel ? thread : string.Empty, channel, text);
        address = new(serviceUrl, conversationId, channel ? thread : id, bot);
        return true;
    }

    /// <summary>Reads a string without trusting its JSON type.</summary>
    /// <param name="element">The parent object.</param>
    /// <param name="name">The property name.</param>
    /// <returns>The string or an empty value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string String(JsonElement element, string name)
    {
        var property = Property(element, name);
        return property.ValueKind == JsonValueKind.String ? property.GetString()! : string.Empty;
    }

    /// <summary>Recognizes tenant-bound lifecycle notifications that need only acknowledgement.</summary>
    /// <param name="activity">The authenticated Connector activity.</param>
    /// <param name="options">The expected tenant.</param>
    /// <returns>Whether this event can be acknowledged without a command.</returns>
    internal static bool IsLifecycle(JsonElement activity, TeamsOptions options)
    {
        if (String(activity, "channelId") != "msteams"
            || String(activity, "type") is not ("conversationUpdate" or "installationUpdate" or "messageReaction" or "typing"))
        {
            return false;
        }

        var tenant = String(Property(Property(activity, "channelData"), "tenant"), "id");
        return Guid.TryParse(tenant, out var tenantId) && tenantId == options.TenantId;
    }

    /// <summary>Checks the channel and tenant-bound sender.</summary>
    /// <param name="activity">The activity.</param>
    /// <param name="options">The expected tenant.</param>
    /// <param name="user">The Entra sender identifier.</param>
    /// <returns>Whether the activity has a supported identity.</returns>
    private static bool TryIdentity(JsonElement activity, TeamsOptions options, out Guid user)
    {
        user = Guid.Empty;
        if (String(activity, "type") != "message" || String(activity, "channelId") != "msteams")
        {
            return false;
        }

        var tenant = String(Property(Property(activity, "channelData"), "tenant"), "id");
        return Guid.TryParse(tenant, out var tenantId) && tenantId == options.TenantId
            && Guid.TryParse(String(Property(activity, "from"), "aadObjectId"), out user) && user != Guid.Empty;
    }

    /// <summary>Checks bounded reply identifiers and the Microsoft destination.</summary>
    /// <param name="id">The activity identifier.</param>
    /// <param name="conversation">The conversation identifier.</param>
    /// <param name="bot">The bot recipient.</param>
    /// <param name="serviceUrl">The reply destination.</param>
    /// <returns>Whether the route is complete and bounded.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ValidRoute(string id, string conversation, string bot, string serviceUrl) =>
        Bounded(id, IdentifierLimit) && Bounded(conversation, ConversationLimit)
        && Bounded(bot, IdentifierLimit) && TeamsServiceUrl.IsAllowed(serviceUrl);

    /// <summary>Converts a message or isolated card submission to a command.</summary>
    /// <param name="activity">The activity.</param>
    /// <param name="bot">The bot recipient identifier.</param>
    /// <param name="channel">Whether a mention is required.</param>
    /// <returns>The accepted command or an empty value.</returns>
    private static string Command(JsonElement activity, string bot, bool channel)
    {
        var value = Property(activity, "value");
        if (value.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))
        {
            var action = String(value, "action");
            var approval = String(value, "approval");
            return action is not ("approve" or "deny") || !Bounded(approval, ApprovalLimit) || approval.AsSpan().ContainsAny(" \t\r\n")
                ? string.Empty
                : $"{action} {approval}";
        }

        return MessageText(activity, bot, channel);
    }

    /// <summary>Removes only bot mentions from message text.</summary>
    /// <param name="activity">The activity.</param>
    /// <param name="bot">The bot recipient identifier.</param>
    /// <param name="channel">Whether a mention is required.</param>
    /// <returns>The accepted text or an empty value.</returns>
    private static string MessageText(JsonElement activity, string bot, bool channel)
    {
        var text = String(activity, "text");
        var mentioned = !channel;
        var entities = Property(activity, "entities");
        if (entities.ValueKind != JsonValueKind.Array)
        {
            return mentioned ? text.Trim() : string.Empty;
        }

        foreach (var entity in entities.EnumerateArray())
        {
            if (String(entity, "type") != "mention" || String(Property(entity, nameof(mentioned)), "id") != bot)
            {
                continue;
            }

            var mention = String(entity, nameof(text));
            if (mention.Length == 0 || !text.Contains(mention, StringComparison.Ordinal))
            {
                continue;
            }

            text = text.Replace(mention, string.Empty, StringComparison.Ordinal);
            mentioned = true;
        }

        return mentioned ? text.Trim() : string.Empty;
    }

    /// <summary>Safely reads an optional property.</summary>
    /// <param name="element">The parent object.</param>
    /// <param name="name">The property name.</param>
    /// <returns>The property or an undefined element.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static JsonElement Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var property) ? property : default;

    /// <summary>Checks required string length.</summary>
    /// <param name="value">The input string.</param>
    /// <param name="maximum">The permitted maximum length.</param>
    /// <returns>Whether the string fits the boundary.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Bounded(string value, int maximum) => !string.IsNullOrWhiteSpace(value) && value.Length <= maximum;

    /// <summary>Finds the root activity for a channel reply.</summary>
    /// <param name="activity">The incoming activity.</param>
    /// <param name="id">The incoming activity identifier.</param>
    /// <returns>The parent or current root identifier.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Thread(JsonElement activity, string id)
    {
        var root = String(activity, "replyToId");
        return root.Length == 0 ? id : root;
    }
}
