// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace AgentGrid.Engine.TestDevices;

/// <summary>Lists installed local virtual devices without starting them or opening device sessions.</summary>
internal static class LocalEmulators
{
    /// <summary>Characters allowed in Android virtual device identifiers.</summary>
    private static readonly SearchValues<char> _avdCharacters = SearchValues.Create("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_.-");

    /// <summary>Finds installed Android AVDs and available Apple simulators, including stopped devices.</summary>
    /// <param name="token">Discovery lifetime.</param>
    /// <returns>Distinct display names.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<string[]> DiscoverAsync(CancellationToken token) =>
        DiscoverAsync("emulator", OperatingSystem.IsMacOS() ? "/usr/bin/xcrun" : null, DeviceProcess.RunAsync, token);

    /// <summary>Queries explicit installed tools through a bounded process runner.</summary>
    /// <param name="android">Installed Android emulator executable.</param>
    /// <param name="apple">Installed Apple tool executable.</param>
    /// <param name="run">Bounded process runner.</param>
    /// <param name="token">Discovery lifetime.</param>
    /// <returns>Distinct installed virtual device names.</returns>
    internal static async Task<string[]> DiscoverAsync(
        string? android,
        string? apple,
        Func<string, string[], CancellationToken, Task<byte[]>> run,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        const int discoverySeconds = 3;
        timeout.CancelAfter(TimeSpan.FromSeconds(discoverySeconds));
        var names = new SortedSet<string>(StringComparer.Ordinal);
        var avds = android is null ? null : QueryAsync(android, ["-list-avds"], run, timeout.Token, token);
        var simulators = apple is null ? null : QueryAsync(apple, ["simctl", "list", "devices", "available", "--json"], run, timeout.Token, token);
        if (avds is not null)
        {
            var output = await avds.ConfigureAwait(false);
            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!line.AsSpan().ContainsAnyExcept(_avdCharacters))
                {
                    _ = names.Add($"Android · {line}");
                }
            }
        }

        if (simulators is not null)
        {
            var output = await simulators.ConfigureAwait(false);
            ParseApple(output, names);
        }

        token.ThrowIfCancellationRequested();
        return [.. names];
    }

    /// <summary>Reads optional platform inventory while preserving caller cancellation.</summary>
    /// <param name="executable">Absolute installed executable.</param>
    /// <param name="arguments">Fixed inventory arguments.</param>
    /// <param name="run">Process runner.</param>
    /// <param name="timeout">Bounded discovery token.</param>
    /// <param name="caller">Caller cancellation.</param>
    /// <returns>Inventory text or an empty optional result.</returns>
    private static async Task<string> QueryAsync(
        string executable,
        string[] arguments,
        Func<string, string[], CancellationToken, Task<byte[]>> run,
        CancellationToken timeout,
        CancellationToken caller)
    {
        try
        {
            return Encoding.UTF8.GetString(await run(executable, arguments, timeout).WaitAsync(timeout).ConfigureAwait(false));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException && !caller.IsCancellationRequested)
        {
            return string.Empty;
        }
    }

    /// <summary>Extracts iOS names without relying on active simulator transports.</summary>
    /// <param name="output">simctl JSON output.</param>
    /// <param name="names">Distinct inventory names.</param>
    private static void ParseApple(string output, SortedSet<string> names)
    {
        try
        {
            using var document = JsonDocument.Parse(output);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("devices", out var devices) || devices.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (var runtime in devices.EnumerateObject())
            {
                if (!runtime.Name.Contains(".iOS-", StringComparison.Ordinal) || runtime.Value.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var device in runtime.Value.EnumerateArray())
                {
                    AddDevice(device, names);
                }
            }
        }
        catch (JsonException)
        {
            // Optional discovery tolerates absent or incompatible simulator runtimes.
        }
    }

    /// <summary>Adds a well-formed available simulator to the local inventory.</summary>
    /// <param name="device">Simulator entry.</param>
    /// <param name="names">Display names.</param>
    private static void AddDevice(JsonElement device, SortedSet<string> names)
    {
        if (device.ValueKind == JsonValueKind.Object
            && (!device.TryGetProperty("isAvailable", out var available) || available.ValueKind != JsonValueKind.False)
            && device.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
            && device.TryGetProperty("state", out var state) && state.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(name.GetString()))
        {
            _ = names.Add($"iOS · {name.GetString()} ({state.GetString()})");
        }
    }
}
