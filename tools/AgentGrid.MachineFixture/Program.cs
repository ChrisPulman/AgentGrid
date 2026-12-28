// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.MachineFixture;

/// <summary>Exercises the machine protocol without allocating infrastructure.</summary>
internal static class Program
{
    /// <summary>Reads one operation from the production provider process transport.</summary>
    /// <param name="args">Exactly one operation.</param>
    /// <returns>The fixture status.</returns>
    internal static async Task<int> Main(string[] args)
    {
        var root = Environment.GetEnvironmentVariable("AGENTGRID_MACHINE_FIXTURE_HOME");
        if (args is not [var action] || !IsHome(root))
        {
            return 1;
        }

        var mode = Environment.GetEnvironmentVariable("AGENTGRID_MACHINE_FIXTURE_MODE");
        if (mode == "hang")
        {
            await Task.Delay(Timeout.InfiniteTimeSpan).ConfigureAwait(false);
            return 1;
        }

        if (mode == "noise")
        {
            const int oversized = 65_537;
            await Console.Out.WriteAsync(new string('x', oversized)).ConfigureAwait(false);
            return 0;
        }

        await using var stream = Console.OpenStandardInput();
        using var input = await JsonDocument.ParseAsync(stream).ConfigureAwait(false);
        var request = input.RootElement;
        var id = request.GetProperty("id").GetGuid();
        var path = Path.Combine(root, id.ToString("N"));
        var recovery = string.Empty;
        if (action == "provision")
        {
            await File.WriteAllTextAsync(path, "owned fixture").ConfigureAwait(false);
        }

        if (action == "recover" && File.Exists(path))
        {
            recovery = $"{path}.recovery";
            await File.WriteAllTextAsync(recovery, "fixture recovery").ConfigureAwait(false);
        }

        if (action == "release")
        {
            File.Delete(path);
        }

        return await ReplyAsync(action, request, id, recovery, TimeProvider.System).ConfigureAwait(false);
    }

    /// <summary>Requires an existing disposable fixture directory.</summary>
    /// <param name="root">Explicit fixture home.</param>
    /// <returns>Whether the fixture can run.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static bool IsHome([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? root) =>
        !string.IsNullOrWhiteSpace(root) && Path.IsPathFullyQualified(root) && Directory.Exists(root);

    /// <summary>Writes one complete JSON result.</summary>
    /// <param name="action">Requested operation.</param>
    /// <param name="request">Infrastructure request.</param>
    /// <param name="id">Transaction to echo.</param>
    /// <param name="recovery">Existing recovered artifact.</param>
    /// <param name="clock">The fixture quote clock.</param>
    /// <returns>The exit status.</returns>
    private static async Task<int> ReplyAsync(string action, JsonElement request, Guid id, string recovery, TimeProvider clock)
    {
        await using var output = Console.OpenStandardOutput();
        await using var writer = new Utf8JsonWriter(output);
        writer.WriteStartObject();
        writer.WriteNumber("version", 1);
        writer.WriteString("id", id);
        writer.WriteNumber("costUsd", 1);
        writer.WriteString("validUntil", clock.GetUtcNow().AddMinutes(1));
        writer.WriteString("summary", "Disposable local protocol fixture");
        writer.WriteBoolean("budgetEnforced", true);
        writer.WriteBoolean("lifetimeEnforced", true);
        writer.WriteString("alias", "fixture-machine");
        writer.WriteString("checkout", "/home/fixture/project");
        writer.WritePropertyName("deadline");
        request.GetProperty("deadline").WriteTo(writer);
        writer.WriteString("recovery", recovery);
        writer.WriteBoolean("released", action == "release");
        writer.WriteEndObject();
        await writer.FlushAsync().ConfigureAwait(false);
        return 0;
    }
}
