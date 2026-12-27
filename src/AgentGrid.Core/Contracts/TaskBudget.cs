// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Bounds one task, including every orchestrator turn and worker attempt.</summary>
internal sealed record TaskBudget
{
    /// <summary>The default grace for delayed or missing usage reports.</summary>
    internal const int DefaultTelemetryTimeoutSeconds = 120;

    /// <summary>The largest supported token price, keeping decimal estimates within range.</summary>
    private const decimal MaxPrice = 1_000_000_000;

    /// <summary>Gets the reported token count that produces a warning. Zero disables it.</summary>
    public long WarnTokens { get; init; }

    /// <summary>Gets the reported token count that pauses work. Zero disables it.</summary>
    public long PauseTokens { get; init; }

    /// <summary>Gets the estimated cost that produces a warning. Zero disables it.</summary>
    public decimal WarnCost { get; init; }

    /// <summary>Gets the estimated cost that pauses work. Zero disables it.</summary>
    public decimal PauseCost { get; init; }

    /// <summary>Gets an explicit input token price per million tokens, or null when unknown.</summary>
    public decimal? InputPricePerMillion { get; init; }

    /// <summary>Gets an explicit output token price per million tokens, or null when unknown.</summary>
    public decimal? OutputPricePerMillion { get; init; }

    /// <summary>Gets the currency of both prices and cost limits.</summary>
    public string Currency { get; init; } = string.Empty;

    /// <summary>Gets the maximum telemetry delay in seconds before work pauses. Zero permits missing telemetry.</summary>
    public int TelemetryTimeoutSeconds { get; init; } = DefaultTelemetryTimeoutSeconds;

    /// <summary>Gets whether every configured value is usable.</summary>
    internal bool IsValid => HasValidLimits && HasValidRates && ((WarnCost == 0 && PauseCost == 0) || HasPrices);

    /// <summary>Gets whether explicitly supplied prices can produce an estimate.</summary>
    internal bool HasPrices => InputPricePerMillion is >= 0 and <= MaxPrice && OutputPricePerMillion is >= 0 and <= MaxPrice && !string.IsNullOrWhiteSpace(Currency);

    /// <summary>Gets whether limits are nonnegative.</summary>
    private bool HasValidLimits => WarnTokens >= 0 && PauseTokens >= 0 && WarnCost >= 0 && PauseCost >= 0 && TelemetryTimeoutSeconds >= 0;

    /// <summary>Gets whether optional rates fit the supported decimal range.</summary>
    private bool HasValidRates => InputPricePerMillion is not (< 0 or > MaxPrice) && OutputPricePerMillion is not (< 0 or > MaxPrice);
}
