// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.TeamsRelay;

namespace AgentGrid.Tests;

/// <summary>Checks tenant identity, mentions, thread routing and Adaptive Card boundaries.</summary>
internal sealed class TeamsRelayTests
{
    /// <summary>The personal conversation kind.</summary>
    private const string Personal = "personal";

    /// <summary>The sample direct message.</summary>
    private const string Hello = "hello";

    /// <summary>The channel conversation kind.</summary>
    private const string Channel = "channel";

    /// <summary>The opaque approval identifier.</summary>
    private const string Approval = "opaque-id";

    /// <summary>The configured test tenant.</summary>
    private static readonly Guid _tenant = Guid.NewGuid();

    /// <summary>The test sender identity.</summary>
    private static readonly Guid _user = Guid.NewGuid();

    /// <summary>The application configuration used only for local parsing.</summary>
    private static readonly TeamsOptions _options = new(_tenant, Guid.NewGuid(), "unused-test-credential");

    /// <summary>Exact trusted Connector hosts are required.</summary>
    /// <param name="url">The candidate destination.</param>
    /// <param name="expected">Whether the URL belongs to the supported cloud.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("https://smba.trafficmanager.net/amer/", true)]
    [Arguments("https://smba.infra.teams.microsoft.com/teams/", true)]
    [Arguments("http://smba.trafficmanager.net/amer/", false)]
    [Arguments("https://smba.trafficmanager.net.evil.example/", false)]
    [Arguments("https://user@smba.trafficmanager.net/", false)]
    [Arguments("https://smba.trafficmanager.net:444/", false)]
    [Arguments("https://smba.trafficmanager.net/?destination=elsewhere", false)]
    [Arguments("https://127.0.0.1/", false)]
    internal async Task RestrictsConnectorDestinations(string url, bool expected) =>
        await Assert.That(TeamsServiceUrl.IsAllowed(url)).IsEqualTo(expected);

    /// <summary>Direct messages preserve Entra identity and use the incoming activity as reply target.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AcceptsPersonalMessage()
    {
        var activity = Activity(Personal, Hello);
        await Assert.That(TeamsActivityParser.TryParse(activity, _options, out var message, out var address)).IsTrue();
        await Assert.That(message!.User).IsEqualTo(_user);
        await Assert.That(message.Tenant).IsEqualTo(_tenant);
        await Assert.That(message.Thread).IsEmpty();
        await Assert.That(address!.Activity).IsEqualTo("activity");
    }

    /// <summary>Channel commands require the bot mention and replies retain the root identifier.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RequiresMentionAndKeepsThread()
    {
        await Assert.That(TeamsActivityParser.TryParse(Activity(Channel, Hello), _options, out _, out _)).IsFalse();
        var activity = Activity(Channel, "<at>AgentGrid</at> status", true, "root");
        await Assert.That(TeamsActivityParser.TryParse(activity, _options, out var message, out var address)).IsTrue();
        await Assert.That(message!.Text).IsEqualTo("status");
        await Assert.That(message.Thread).IsEqualTo("root");
        await Assert.That(address!.Activity).IsEqualTo("root");
    }

    /// <summary>Card actions cannot smuggle an additional command through the text field.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task IsolatesApprovalSubmit()
    {
        var activity = Activity(Channel, "run a different command", false, "root", new { action = "approve", approval = Approval });
        await Assert.That(TeamsActivityParser.TryParse(activity, _options, out var message, out _)).IsTrue();
        await Assert.That(message!.Text).IsEqualTo("approve opaque-id");
        await Assert.That(TeamsActivityParser.TryParse(Activity(Personal, "status", value: new { action = "run", approval = "id" }), _options, out _, out _)).IsFalse();
    }

    /// <summary>Other tenants and malformed nested JSON are rejected.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsOtherTenantAndMalformedObjects()
    {
        await Assert.That(TeamsActivityParser.TryParse(Activity(Personal, Hello), _options with { TenantId = Guid.NewGuid() }, out _, out _)).IsFalse();
        using var malformed = JsonDocument.Parse("{\"type\":\"message\",\"channelId\":\"msteams\",\"channelData\":7}");
        await Assert.That(TeamsActivityParser.TryParse(malformed.RootElement, _options, out _, out _)).IsFalse();
    }

    /// <summary>Approval cards use matching isolated submit fields and thread references.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CreatesInteractiveApprovalCard()
    {
        var result = TeamsSender.CreateActivity(new("https://smba.trafficmanager.net/amer/", "conversation", "root", "bot"), new("Approval required", Approval, "Allow tool?"));
        await Assert.That(result.GetProperty("replyToId").GetString()).IsEqualTo("root");
        var actions = result.GetProperty("attachments")[0].GetProperty("content").GetProperty("actions");
        await Assert.That(actions[0].GetProperty("data").GetProperty("action").GetString()).IsEqualTo("approve");
        await Assert.That(actions[1].GetProperty("data").GetProperty("approval").GetString()).IsEqualTo(Approval);
    }

    /// <summary>Lifecycle notifications are acknowledged only for the configured Teams tenant.</summary>
    /// <param name="kind">The notification kind.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("conversationUpdate")]
    [Arguments("installationUpdate")]
    [Arguments("messageReaction")]
    [Arguments("typing")]
    internal async Task AcknowledgesTenantBoundLifecycle(string kind)
    {
        var activity = JsonSerializer.SerializeToElement(new
        {
            type = kind,
            channelId = "msteams",
            channelData = new { tenant = new { id = _tenant } },
        });
        await Assert.That(TeamsActivityParser.IsLifecycle(activity, _options)).IsTrue();
        await Assert.That(TeamsActivityParser.TryParse(activity, _options, out _, out _)).IsFalse();
        await Assert.That(TeamsActivityParser.IsLifecycle(activity, _options with { TenantId = Guid.NewGuid() })).IsFalse();
        await Assert.That(TeamsActivityParser.IsLifecycle(Activity(Personal, Hello), _options)).IsFalse();
    }

    /// <summary>Builds a representative Connector-authenticated Teams message.</summary>
    /// <param name="type">The conversation kind.</param>
    /// <param name="text">The message text.</param>
    /// <param name="mention">Whether the bot is mentioned.</param>
    /// <param name="root">The parent message identifier.</param>
    /// <param name="value">Optional submit data.</param>
    /// <returns>The activity JSON.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static JsonElement Activity(string type, string text, bool mention = false, string root = "", object? value = null) => JsonSerializer.SerializeToElement(new
    {
        type = "message",
        channelId = "msteams",
        id = "activity",
        serviceUrl = "https://smba.trafficmanager.net/amer/",
        from = new { aadObjectId = _user },
        recipient = new { id = "bot" },
        conversation = new { id = "conversation", conversationType = type },
        channelData = new { tenant = new { id = _tenant } },
        replyToId = root,
        text,
        value,
        entities = mention ? new[] { new { type = "mention", text = "<at>AgentGrid</at>", mentioned = new { id = "bot" } } } : [],
    });
}
