// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Describes why Copilot gave up. It ends such a turn like a finished one, so only this tells them apart.</summary>
/// <param name="Code">Copilot's name for the problem, or an empty string.</param>
/// <param name="Message">What it says.</param>
internal sealed record CopilotFailure(string Code, string Message)
{
    /// <summary>What Copilot says when only one conversation has reached a limit that its user has set.</summary>
    private const string OwnLimit = "for this session";

    /// <summary>Gets a value indicating whether the account has no usage left.</summary>
    public bool IsLimit => Code switch
    {
        "quota_exceeded" or "free_quota_exceeded" or "overage_limit_reached" or "additional_spend_limit_reached" => true,
        "session_quota_exceeded" or "billing_not_configured" => false,
        _ => !Message.Contains(OwnLimit, StringComparison.OrdinalIgnoreCase) && UsageWords.Read(Message) != AccountState.Unknown,
    };

    /// <summary>Reads the event of an error.</summary>
    /// <param name="data">What the event says.</param>
    /// <returns>The failure. It always has a message.</returns>
    internal static CopilotFailure Read(JsonCursor data)
    {
        var code = data["errorCode"u8].GetString();
        var message = data[JsonNames.Message].GetString();
        return new(code, message.Length > 0 ? message : $"GitHub Copilot stopped with an error ({(code.Length > 0 ? code : "unknown")}).");
    }
}
