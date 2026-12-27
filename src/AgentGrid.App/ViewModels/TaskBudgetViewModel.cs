// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Edits an optional task budget with explicit prices and telemetry behavior.</summary>
internal sealed class TaskBudgetViewModel : ViewModel
{
    /// <summary>Gets or sets whether limits apply.</summary>
    public bool IsEnabled { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the warning token count.</summary>
    public string WarnTokens { get; set => Set(ref field, value ?? string.Empty); } = "0";

    /// <summary>Gets or sets the pause token count.</summary>
    public string PauseTokens { get; set => Set(ref field, value ?? string.Empty); } = "0";

    /// <summary>Gets or sets the warning cost.</summary>
    public string WarnCost { get; set => Set(ref field, value ?? string.Empty); } = "0";

    /// <summary>Gets or sets the pause cost.</summary>
    public string PauseCost { get; set => Set(ref field, value ?? string.Empty); } = "0";

    /// <summary>Gets or sets the input token price per million.</summary>
    public string InputPrice { get; set => Set(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets or sets the output token price per million.</summary>
    public string OutputPrice { get; set => Set(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets or sets the explicit price currency.</summary>
    public string Currency { get; set => Set(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets or sets the maximum telemetry delay.</summary>
    public string TelemetrySeconds { get; set => Set(ref field, value ?? string.Empty); } = "120";

    /// <summary>Reads validated values. Invalid input remains visible for correction.</summary>
    /// <returns>The optional policy.</returns>
    /// <exception cref="InvalidOperationException">A configured value is invalid or required prices are missing.</exception>
    internal TaskBudget? Read()
    {
        if (!IsEnabled)
        {
            return null;
        }

        var budget = new TaskBudget
        {
            WarnTokens = Count(WarnTokens),
            PauseTokens = Count(PauseTokens),
            WarnCost = Cost(WarnCost),
            PauseCost = Cost(PauseCost),
            InputPricePerMillion = Price(InputPrice),
            OutputPricePerMillion = Price(OutputPrice),
            Currency = Currency.Trim(),
            TelemetryTimeoutSeconds = Seconds(TelemetrySeconds),
        };
        return budget.IsValid ? budget : throw new InvalidOperationException("Cost limits require both explicit prices and a currency. Prices must be between zero and one billion.");
    }

    /// <summary>Restores a policy when editing a scheduled or queued task.</summary>
    /// <param name="budget">The saved policy.</param>
    internal void Show(TaskBudget? budget)
    {
        IsEnabled = budget is not null;
        var chosen = budget ?? new TaskBudget();
        WarnTokens = chosen.WarnTokens.ToString(CultureInfo.InvariantCulture);
        PauseTokens = chosen.PauseTokens.ToString(CultureInfo.InvariantCulture);
        WarnCost = chosen.WarnCost.ToString(CultureInfo.InvariantCulture);
        PauseCost = chosen.PauseCost.ToString(CultureInfo.InvariantCulture);
        InputPrice = FormatPrice(chosen.InputPricePerMillion);
        OutputPrice = FormatPrice(chosen.OutputPricePerMillion);
        Currency = chosen.Currency;
        TelemetrySeconds = chosen.TelemetryTimeoutSeconds.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Reads a nonnegative whole token count.</summary>
    /// <param name="text">The value written by the user.</param>
    /// <returns>The parsed value.</returns>
    /// <exception cref="InvalidOperationException">The value cannot be parsed as a nonnegative number.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static long Count(string text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
        ? value
        : throw new InvalidOperationException("Token thresholds must be nonnegative whole numbers.");

    /// <summary>Reads the explicit telemetry grace period.</summary>
    /// <param name="text">The value written by the user.</param>
    /// <returns>The parsed value.</returns>
    /// <exception cref="InvalidOperationException">The value cannot be parsed as a nonnegative number.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Seconds(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
        ? value
        : throw new InvalidOperationException("Telemetry timeout must be a nonnegative whole number of seconds.");

    /// <summary>Reads a nonnegative cost threshold.</summary>
    /// <param name="text">The value written by the user.</param>
    /// <returns>The parsed value.</returns>
    /// <exception cref="InvalidOperationException">The value cannot be parsed as a nonnegative number.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static decimal Cost(string text) => decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
        ? value
        : throw new InvalidOperationException("Cost thresholds must be nonnegative numbers using a decimal point.");

    /// <summary>Reads an explicitly supplied price without guessing one from account allowances.</summary>
    /// <param name="text">The value written by the user.</param>
    /// <returns>The parsed value.</returns>
    /// <exception cref="InvalidOperationException">The value cannot be parsed as a nonnegative number.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static decimal? Price(string text) => string.IsNullOrWhiteSpace(text) ? null : Cost(text);

    /// <summary>Shows an optional price without replacing unknown with zero.</summary>
    /// <param name="price">The optional explicit price.</param>
    /// <returns>The price text or an empty field.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string FormatPrice(decimal? price) => price?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
}
