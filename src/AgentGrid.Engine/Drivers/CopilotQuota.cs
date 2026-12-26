// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Holds what is left of one kind of usage of a Copilot account.</summary>
/// <param name="IsKnown">Whether the account has this kind.</param>
/// <param name="IsEmpty">Whether nothing is left and nobody pays for more.</param>
/// <param name="ResetsAt">When there is some again, in Unix seconds, or zero when that is not known.</param>
[StructLayout(LayoutKind.Auto)]
internal readonly record struct CopilotQuota(bool IsKnown, bool IsEmpty, long ResetsAt)
{
    /// <summary>The plan that counts conversations. All others count credits or premium requests.</summary>
    private const string FreePlan = "free";

    /// <summary>Gets the used part from 0 to 100, or null when Copilot does not say it or has no limit.</summary>
    public int? Percent { get; private init; }

    /// <summary>Reads one kind of usage.</summary>
    /// <param name="quota">What Copilot says about it.</param>
    /// <returns>What is left.</returns>
    internal static CopilotQuota Read(JsonCursor quota)
    {
        if (!quota.Exists)
        {
            return default;
        }

        var isUsed = IsUsed(quota);
        var goesOn = IsTrue(quota["isUnlimitedEntitlement"u8]) || IsTrue(quota["overageAllowedWithExhaustedQuota"u8]) || IsTrue(quota["usageAllowedWithExhaustedQuota"u8]);
        return isUsed is null && !goesOn
            ? default
            : new(IsKnown: true, isUsed is true && !goesOn, UsageReader.ReadTime(quota["resetDate"u8])) { Percent = ReadPercent(quota) };
    }

    /// <summary>Decides whether an account can work.</summary>
    /// <param name="credits">Its credits or premium requests.</param>
    /// <param name="chat">Its conversations.</param>
    /// <param name="plan">The name of its plan, or an empty string when that is not known.</param>
    /// <returns>The state of the account.</returns>
    internal static AccountReport Judge(in CopilotQuota credits, in CopilotQuota chat, string plan)
    {
        var isChat = plan == FreePlan || !credits.IsKnown;
        var quota = isChat ? chat : credits;
        var isDoubtful = plan.Length == 0 && credits.IsKnown && chat.IsKnown && credits.IsEmpty != chat.IsEmpty;
        return !quota.IsKnown || isDoubtful ? default : quota.Report(isChat ? "Monthly · chat" : "Monthly · credits");
    }

    /// <summary>Reads the used part.</summary>
    /// <param name="quota">What Copilot says about it.</param>
    /// <returns>The part from 0 to 100, or null when Copilot does not say it or has no limit.</returns>
    private static int? ReadPercent(JsonCursor quota)
    {
        var rest = quota["remainingPercentage"u8];
        return rest.Token == JsonTokenType.Number && !IsTrue(quota["isUnlimitedEntitlement"u8]) ? UsageReader.Round(UsageWindow.Full - rest.GetDouble()) : null;
    }

    /// <summary>Checks whether nothing is left. Newer versions say it in one word. The rest of the percentage can be less than one.</summary>
    /// <param name="quota">What Copilot says about one kind of usage.</param>
    /// <returns>Whether it is used up, or <see langword="null"/> when the answer does not say it.</returns>
    private static bool? IsUsed(JsonCursor quota)
    {
        var rest = quota["remainingPercentage"u8];
        return quota["hasQuota"u8].Token switch
        {
            JsonTokenType.True => false,
            JsonTokenType.False => true,
            _ => rest.Token == JsonTokenType.Number ? rest.GetDouble() <= 0 : null,
        };
    }

    /// <summary>Checks a value.</summary>
    /// <param name="value">The value.</param>
    /// <returns>Whether it is true.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsTrue(JsonCursor value) => value.Token == JsonTokenType.True;

    /// <summary>Tells what this usage means for the account.</summary>
    /// <param name="name">The name of the limit.</param>
    /// <returns>The state of the account.</returns>
    private AccountReport Report(string name)
    {
        UsageWindow[]? usage = Percent is { } percent ? [new(name, percent, ResetsAt, IsForAll: true)] : null;
        if (!IsEmpty)
        {
            return new(AccountState.Ready, 0) { Usage = usage };
        }

        return new(ResetsAt > 0 ? AccountState.UsedUp : AccountState.NoCredits, ResetsAt) { Usage = usage };
    }
}
