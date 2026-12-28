// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services.Reporting;

/// <summary>Local reporting preferences, independent of task enforcement and provider credentials.</summary>
internal sealed record FleetPolicy
{
    /// <summary>Maximum editable configuration size.</summary>
    private const int MaximumLength = 65_536;

    /// <summary>Gets the model rates, in USD per million tokens.</summary>
    public ModelRate[] Rates { get; init; } = [];

    /// <summary>Gets explicit shared-account aliases.</summary>
    public QuotaPoolOverride[] Pools { get; init; } = [];

    /// <summary>Reads the saved configuration without mutating it.</summary>
    /// <param name="folder">Master directory.</param>
    /// <returns>Saved preferences or a blank configuration.</returns>
    internal static FleetPolicy Load(string folder)
    {
        var path = Path.Combine(folder, "reporting.json");
        return File.Exists(path) ? Parse(File.ReadAllText(path)) : new();
    }

    /// <summary>Parses and checks all values before replacing saved preferences.</summary>
    /// <param name="text">Edited JSON.</param>
    /// <returns>Validated preferences.</returns>
    /// <exception cref="InvalidDataException">Missing or out-of-range settings.</exception>
    internal static FleetPolicy Parse(string text)
    {
        if (text.Length > MaximumLength || JsonSerializer.Deserialize(text, FleetPolicyJson.Default.FleetPolicy) is not { Rates: not null, Pools: not null } policy)
        {
            throw new InvalidDataException("Enter a reporting configuration of at most 65,536 characters.");
        }

        HashSet<string> models = [with(StringComparer.OrdinalIgnoreCase)];
        foreach (var rate in policy.Rates)
        {
            if (rate is null || string.IsNullOrWhiteSpace(rate.Model) || !models.Add(rate.Model.Trim()) || !ValidRate(rate))
            {
                throw new InvalidDataException("Use each model once with nonnegative input, output and cached USD rates up to 1,000,000.");
            }
        }

        CheckPools(policy.Pools);
        return policy;
    }

    /// <summary>Writes an explicit, validated change atomically.</summary>
    /// <param name="folder">Master directory.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal void Save(string folder) => PrivateFile.Write(Path.Combine(folder, "reporting.json"), JsonSerializer.SerializeToUtf8Bytes(this, FleetPolicyJson.Default.FleetPolicy));

    /// <summary>Returns the safe editable JSON.</summary>
    /// <returns>Indented configuration.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal string Format() => JsonSerializer.Serialize(this, FleetPolicyJson.Default.FleetPolicy);

    /// <summary>Validates all prices before computing estimates.</summary>
    /// <param name="rate">Model rate.</param>
    /// <returns>Whether all prices are valid.</returns>
    private static bool ValidRate(ModelRate rate)
    {
        const decimal maximum = 1_000_000;
        return rate.Input is >= 0 and <= maximum && rate.Output is >= 0 and <= maximum && rate.Cached is >= 0 and <= maximum && rate.Model == rate.Model.Trim();
    }

    /// <summary>Rejects incomplete or ambiguous pool memberships.</summary>
    /// <param name="pools">Configured associations.</param>
    /// <exception cref="InvalidDataException">Invalid pool membership.</exception>
    private static void CheckPools(QuotaPoolOverride[] pools)
    {
        HashSet<(Guid Host, string Installation)> seen = [];
        foreach (var pool in pools)
        {
            if (pool is null || pool.HostId == Guid.Empty || string.IsNullOrWhiteSpace(pool.InstallationId) || string.IsNullOrWhiteSpace(pool.PoolId) || !seen.Add((pool.HostId, pool.InstallationId)))
            {
                throw new InvalidDataException("Specify one named pool per host ID and installation ID.");
            }
        }
    }
}
