// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.App.Services.Machines;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Verifies approval metadata and cleanup across the provider command boundary.</summary>
internal sealed class MachineProviderTests
{
    /// <summary>Amount beyond the fixture budget.</summary>
    private const decimal Excess = 100;

    /// <summary>Owner budget.</summary>
    private const decimal Budget = 2;

    /// <summary>Owned task text which must never reach the infrastructure command.</summary>
    private const string SecretTask = "review private changes";

    /// <summary>The disposable fixture checkout.</summary>
    private const string Checkout = "/home/agent/project";

    /// <summary>The accepted SSH route.</summary>
    private const string Alias = "temporary-machine";

    /// <summary>The complete operation sequence.</summary>
    private static readonly string[] Actions = ["quote", "provision", "recover", "release"];

    /// <summary>Quotes, provisions, recovers and releases the same transaction.</summary>
    /// <returns>The protocol checks.</returns>
    [Test]
    internal async Task ReviewedTransaction()
    {
        using var folder = new TestFolder();
        var artifact = Path.Combine(folder.Path, "recovered.bundle");
        await File.WriteAllTextAsync(artifact, "fixture");
        var clock = new ManualTime();
        var actions = new List<string>();
        var ids = new List<Guid>();
        var provider = new MachineProvider(
            async (executable, action, json, token) =>
            {
                await Assert.That(json).DoesNotContain(SecretTask);
                using var document = JsonDocument.Parse(json);
                await Assert.That(document.RootElement.GetProperty("spec").TryGetProperty("agent", out _)).IsFalse();
                var request = JsonSerializer.Deserialize(json, MachineProviderJson.Default.MachineProviderRequest)!;
                actions.Add(action);
                ids.Add(request.Id);
                return Encode(new()
                {
                    Version = 1,
                    Id = request.Id,
                    CostUsd = 1,
                    ValidUntil = clock.GetUtcNow().AddMinutes(1),
                    BudgetEnforced = true,
                    LifetimeEnforced = true,
                    Summary = "One isolated machine",
                    Alias = Alias,
                    Checkout = Checkout,
                    Deadline = request.Deadline,
                    Recovery = action == "recover" ? artifact : string.Empty,
                    Released = action == "release",
                });
            },
            clock);
        var quote = await provider.QuoteAsync(Spec(), CancellationToken.None);
        var target = await provider.ProvisionAsync(quote, clock.GetUtcNow().AddMinutes(1), CancellationToken.None);
        await Assert.That(target.Alias).IsEqualTo(Alias);
        await Assert.That(target.Checkout).IsEqualTo(Checkout);
        clock.Advance(TimeSpan.FromHours(1));
        await Assert.That(await provider.RecoverAsync(quote, CancellationToken.None)).IsEqualTo(artifact);
        await provider.ReleaseAsync(quote, CancellationToken.None);
        await Assert.That(actions).IsEquivalentTo(Actions);
        foreach (var id in ids)
        {
            await Assert.That(id).IsEqualTo(quote.Id);
        }
    }

    /// <summary>Rejects malformed or unbudgeted offers.</summary>
    /// <param name="failure">The provider defect.</param>
    /// <returns>The refusal checks.</returns>
    [Test]
    [Arguments("identity")]
    [Arguments("budget")]
    [Arguments("expiry")]
    [Arguments("unenforced")]
    [Arguments("json")]
    [Arguments("oversize")]
    internal async Task RejectQuote(string failure)
    {
        var clock = new ManualTime();
        var provider = new MachineProvider(
            (_, _, json, _) =>
            {
                var request = JsonSerializer.Deserialize(json, MachineProviderJson.Default.MachineProviderRequest)!;
                var reply = new MachineProviderReply
                {
                    Version = 1,
                    Id = failure == "identity" ? Guid.NewGuid() : request.Id,
                    CostUsd = failure == "budget" ? Excess : 1,
                    ValidUntil = failure == "expiry" ? clock.GetUtcNow() : clock.GetUtcNow().AddMinutes(1),
                    Summary = Alias,
                    BudgetEnforced = failure != "unenforced",
                    LifetimeEnforced = true,
                };
                const int tooLong = 65_537;
                var text = failure switch
                {
                    "json" => "{",
                    "oversize" => new('x', tooLong),
                    _ => Encode(reply),
                };
                return Task.FromResult(text);
            },
            clock);
        await Assert.That(() => provider.QuoteAsync(Spec(), CancellationToken.None)).Throws<IOException>();
    }

    /// <summary>Rejects a provider which changes scope during provisioning or cannot confirm cleanup.</summary>
    /// <param name="failure">The invalid reply field.</param>
    /// <returns>The refusal checks.</returns>
    [Test]
    [Arguments("cost")]
    [Arguments("deadline")]
    [Arguments("alias")]
    [Arguments("checkout")]
    [Arguments("release")]
    [Arguments("recovery")]
    internal async Task RejectMutation(string failure)
    {
        var clock = new ManualTime();
        var quote = new MachineQuote(Guid.NewGuid(), Spec(), 1, clock.GetUtcNow().AddMinutes(1), Alias);
        var deadline = clock.GetUtcNow().AddMinutes(1);
        var provider = new MachineProvider(
            (_, _, json, _) =>
            {
                var request = JsonSerializer.Deserialize(json, MachineProviderJson.Default.MachineProviderRequest)!;
                return Task.FromResult(Encode(new()
                {
                    Version = 1,
                    Id = request.Id,
                    CostUsd = failure == "cost" ? 0 : quote.CostUsd,
                    Deadline = failure == "deadline" ? default : deadline,
                    BudgetEnforced = true,
                    LifetimeEnforced = true,
                    Alias = failure == "alias" ? "-oUnsafe" : Alias,
                    Checkout = failure == "checkout" ? "/home/../escape" : Checkout,
                    Released = false,
                    Recovery = "relative.bundle",
                }));
            },
            clock);
        var pending = failure switch
        {
            "release" => provider.ReleaseAsync(quote, CancellationToken.None),
            "recovery" => provider.RecoverAsync(quote, CancellationToken.None),
            _ => provider.ProvisionAsync(quote, deadline, CancellationToken.None),
        };
        await Assert.That(async () => await pending).Throws<IOException>();
    }

    /// <summary>Refuses embedded repository credentials before calling the command.</summary>
    /// <returns>The validation checks.</returns>
    [Test]
    internal async Task RefuseCredentialsAndExpiredApproval()
    {
        var clock = new ManualTime();
        var count = 0;
        var provider = new MachineProvider(
            (_, _, _, _) =>
            {
                count++;
                return Task.FromResult("{}");
            },
            clock);
        await Assert.That(() => provider.QuoteAsync(Spec() with { Repository = "https://token@example.invalid/repo" }, CancellationToken.None)).Throws<IOException>();
        var expired = new MachineQuote(Guid.NewGuid(), Spec(), 1, clock.GetUtcNow(), Alias);
        await Assert.That(() => provider.ProvisionAsync(expired, clock.GetUtcNow().AddMinutes(1), CancellationToken.None)).Throws<IOException>();
        await Assert.That(count).IsEqualTo(0);
    }

    /// <summary>Exercises the real process transport with an owner-supplied local fixture executable.</summary>
    /// <returns>The process and cancellation checks.</returns>
    /// <exception cref="InvalidOperationException">The explicit fixture was not supplied.</exception>
    [Test]
    [Explicit]
    [NotInParallel]
    internal async Task ExecutableFixture()
    {
        const string modeVariable = "AGENTGRID_MACHINE_FIXTURE_MODE";
        const string homeVariable = "AGENTGRID_MACHINE_FIXTURE_HOME";
        var executable = Environment.GetEnvironmentVariable("AGENTGRID_MACHINE_FIXTURE") ?? throw new InvalidOperationException("Supply the compiled machine fixture.");
        var priorMode = Environment.GetEnvironmentVariable(modeVariable);
        var priorHome = Environment.GetEnvironmentVariable(homeVariable);
        using var folder = new TestFolder();
        Environment.SetEnvironmentVariable(homeVariable, folder.Path);
        Environment.SetEnvironmentVariable(modeVariable, null);
        try
        {
            var provider = new MachineProvider();
            var quote = await provider.QuoteAsync(Spec() with { Provider = executable }, CancellationToken.None);
            var target = await provider.ProvisionAsync(quote, TimeProvider.System.GetUtcNow().AddSeconds(1), CancellationToken.None);
            await Assert.That(target.Alias).IsEqualTo("fixture-machine");
            var recovered = await provider.RecoverAsync(quote, CancellationToken.None);
            await Assert.That(await File.ReadAllTextAsync(recovered)).IsEqualTo("fixture recovery");
            await provider.ReleaseAsync(quote, CancellationToken.None);
            await provider.ReleaseAsync(quote, CancellationToken.None);
            await Assert.That(File.Exists(Path.Combine(folder.Path, quote.Id.ToString("N")))).IsFalse();
            Environment.SetEnvironmentVariable(modeVariable, "noise");
            await Assert.That(() => provider.QuoteAsync(Spec() with { Provider = executable }, CancellationToken.None)).Throws<IOException>();
            Environment.SetEnvironmentVariable(modeVariable, "hang");
            const int milliseconds = 500;
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(milliseconds));
            await Assert.That(() => provider.QuoteAsync(Spec() with { Provider = executable }, cancellation.Token)).Throws<OperationCanceledException>();
        }
        finally
        {
            Environment.SetEnvironmentVariable(modeVariable, priorMode);
            Environment.SetEnvironmentVariable(homeVariable, priorHome);
        }
    }

    /// <summary>Creates the owner selection without contacting any provider.</summary>
    /// <returns>The approved configuration.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static MachineSpec Spec() => new(Environment.ProcessPath!, "linux", "small", "local", 1, Budget, "https://example.invalid/repo", "main", "agent", SecretTask);

    /// <summary>Encodes a reply using the production wire metadata.</summary>
    /// <param name="reply">Fixture result.</param>
    /// <returns>The reply JSON.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Encode(MachineProviderReply reply) => JsonSerializer.Serialize(reply, MachineProviderJson.Default.MachineProviderReply);
}
