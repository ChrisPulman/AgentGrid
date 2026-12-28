// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.App.Services.Remote;

namespace AgentGrid.App.Services.Machines;

/// <summary>Invokes an owner-installed command implementing the disposable machine contract.</summary>
internal sealed partial class MachineProvider : IMachineProvider
{
    /// <summary>The stable protocol version.</summary>
    private const int Version = 1;

    /// <summary>Largest short metadata field.</summary>
    private const int MaximumLabel = 1024;

    /// <summary>Largest provider message in UTF-16 characters.</summary>
    private const int MaximumMessage = 65_536;

    /// <summary>Longest accepted quote validity.</summary>
    private static readonly TimeSpan QuoteWindow = TimeSpan.FromMinutes(15);

    /// <summary>Exchanges one bounded request.</summary>
    private readonly Func<string, string, string, CancellationToken, Task<string>> _exchange;

    /// <summary>Checks expiry using the same clock as the caller.</summary>
    private readonly TimeProvider _clock;

    /// <summary>Initializes a new instance of the <see cref="MachineProvider"/> class.</summary>
    internal MachineProvider()
        : this(ExchangeAsync, TimeProvider.System)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="MachineProvider"/> class.</summary>
    /// <param name="exchange">The command transport.</param>
    /// <param name="clock">The quote clock.</param>
    internal MachineProvider(Func<string, string, string, CancellationToken, Task<string>> exchange, TimeProvider clock) =>
        (_exchange, _clock) = (exchange, clock);

    /// <inheritdoc/>
    public async Task<MachineQuote> QuoteAsync(MachineSpec spec, CancellationToken token)
    {
        Validate(spec);
        var id = Guid.NewGuid();
        var reply = await CallAsync("quote", Request(spec, id, 0, default, default), spec.Provider, token).ConfigureAwait(false);
        var now = _clock.GetUtcNow();
        if (reply.CostUsd < 0 || reply.CostUsd > spec.BudgetUsd || reply.ValidUntil <= now || reply.ValidUntil > now + QuoteWindow
            || !reply.BudgetEnforced || !reply.LifetimeEnforced || reply.Summary.Length is 0 or > MaximumMessage || HasControls(reply.Summary))
        {
            throw new IOException("The provider did not offer a valid quote with an enforced budget and lifetime.");
        }

        return new(id, spec, reply.CostUsd, reply.ValidUntil, reply.Summary);
    }

    /// <inheritdoc/>
    public async Task<MachineTarget> ProvisionAsync(MachineQuote quote, DateTimeOffset deadline, CancellationToken token)
    {
        ValidateQuote(quote);
        var now = _clock.GetUtcNow();
        if (quote.ValidUntil <= now || deadline <= now || deadline > now.AddMinutes(quote.Spec.Minutes))
        {
            throw new IOException("The quote expired or the requested lifetime exceeds approval.");
        }

        var request = Request(quote.Spec, quote.Id, quote.CostUsd, quote.ValidUntil, deadline);
        var reply = await CallAsync("provision", request, quote.Spec.Provider, token).ConfigureAwait(false);
        if (!reply.BudgetEnforced || !reply.LifetimeEnforced || reply.CostUsd != quote.CostUsd || reply.Deadline != deadline
            || !RemoteDiscovery.IsSafeName(reply.Alias) || !IsCheckout(reply.Checkout))
        {
            throw new IOException("The provider did not confirm the approved cost, expiry and isolated SSH checkout.");
        }

        return new(reply.Alias, reply.Checkout);
    }

    /// <inheritdoc/>
    public async Task<string> RecoverAsync(MachineQuote quote, CancellationToken token)
    {
        ValidateQuote(quote);
        var reply = await CallAsync("recover", Request(quote.Spec, quote.Id, quote.CostUsd, quote.ValidUntil, default), quote.Spec.Provider, token).ConfigureAwait(false);
        if (reply.Recovery.Length == 0)
        {
            return string.Empty;
        }

        if (!Path.IsPathFullyQualified(reply.Recovery) || HasControls(reply.Recovery) || !File.Exists(reply.Recovery))
        {
            throw new IOException("The provider did not return an existing local recovery artifact.");
        }

        return reply.Recovery;
    }

    /// <inheritdoc/>
    public async Task ReleaseAsync(MachineQuote quote, CancellationToken token)
    {
        ValidateQuote(quote);
        var reply = await CallAsync("release", Request(quote.Spec, quote.Id, quote.CostUsd, quote.ValidUntil, default), quote.Spec.Provider, token).ConfigureAwait(false);
        if (!reply.Released)
        {
            throw new IOException("The provider has not confirmed release of the transaction's resources.");
        }
    }

    /// <summary>Rejects malformed or credential-bearing requests before invoking owner code.</summary>
    /// <param name="spec">Infrastructure and task selection.</param>
    /// <exception cref="IOException">The selection is invalid.</exception>
    internal static void Validate(MachineSpec spec)
    {
        const int maximumMinutes = 1440;
        const decimal maximumBudget = 100_000;
        if (!IsProgram(spec.Provider)
            || !IsLabel(spec.Image) || !IsLabel(spec.Size) || !IsLabel(spec.Region)
            || spec.Minutes is < 1 or > maximumMinutes || spec.BudgetUsd <= 0 || spec.BudgetUsd > maximumBudget)
        {
            throw new IOException("Choose an installed provider executable, image, size, region, lifetime and positive USD budget.");
        }

        ValidateRepository(spec);
    }

    /// <summary>Confirms an immutable persisted quote without requiring it to remain unexpired during cleanup.</summary>
    /// <param name="quote">The approved transaction.</param>
    /// <exception cref="IOException">The quote is invalid.</exception>
    private static void ValidateQuote(MachineQuote quote)
    {
        Validate(quote.Spec);
        if (quote.Id == Guid.Empty || quote.CostUsd < 0 || quote.CostUsd > quote.Spec.BudgetUsd || quote.ValidUntil == default)
        {
            throw new IOException("The machine quote is invalid.");
        }
    }

    /// <summary>Checks repository and revision syntax without invoking Git.</summary>
    /// <param name="spec">The immutable selection.</param>
    /// <exception cref="IOException">The checkout selection is invalid.</exception>
    private static void ValidateRepository(MachineSpec spec)
    {
        const int maximumRevision = 1024;
        if (!IsRepository(spec.Repository)
            || string.IsNullOrWhiteSpace(spec.Revision) || spec.Revision.Length > maximumRevision || spec.Revision[0] == '-'
            || HasControls(spec.Revision) || string.IsNullOrWhiteSpace(spec.Agent) || string.IsNullOrWhiteSpace(spec.Prompt))
        {
            throw new IOException("Choose an HTTPS repository without embedded credentials, a revision, an agent and a task.");
        }
    }

    /// <summary>Checks the owner-selected executable path.</summary>
    /// <param name="value">Executable path.</param>
    /// <returns>Whether the program exists.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsProgram(string value) => Path.IsPathFullyQualified(value) && File.Exists(value) && !HasControls(value);

    /// <summary>Requires HTTPS without URL credentials or query secrets.</summary>
    /// <param name="value">Repository URL.</param>
    /// <returns>Whether the URL is acceptable.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsRepository(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 && !HasControls(value);

    /// <summary>Builds the infrastructure-only wire request.</summary>
    /// <param name="spec">The owner selection.</param>
    /// <param name="id">Master-issued transaction.</param>
    /// <param name="cost">Approved total.</param>
    /// <param name="valid">Quote acceptance deadline.</param>
    /// <param name="deadline">Resource expiry.</param>
    /// <returns>The redacted command request.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static MachineProviderRequest Request(MachineSpec spec, Guid id, decimal cost, DateTimeOffset valid, DateTimeOffset deadline) =>
        new(Version, id, new(spec.Image, spec.Size, spec.Region, spec.Minutes, spec.BudgetUsd, spec.Repository, spec.Revision), cost, valid, deadline);

    /// <summary>Checks a short infrastructure name.</summary>
    /// <param name="value">Image, size or region.</param>
    /// <returns>Whether it can be reviewed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsLabel(string value) => value.Length is > 0 and <= MaximumLabel && value == value.Trim() && !HasControls(value);

    /// <summary>Rejects control characters in displayable metadata.</summary>
    /// <param name="value">Metadata.</param>
    /// <returns>Whether controls occur.</returns>
    private static bool HasControls(string value)
    {
        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Requires an unambiguous POSIX checkout path.</summary>
    /// <param name="value">Path on the isolated machine.</param>
    /// <returns>Whether the path is absolute and contains no traversal segments.</returns>
    private static bool IsCheckout(string value)
    {
        if (!value.StartsWith('/') || value.Length <= 1 || HasControls(value) || value.Contains('\\'))
        {
            return false;
        }

        foreach (var segment in value.Split('/'))
        {
            if (segment is "." or "..")
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Parses one reply and pins it to the command transaction.</summary>
    /// <param name="action">Provider operation.</param>
    /// <param name="request">Infrastructure metadata.</param>
    /// <param name="executable">Owner-installed command.</param>
    /// <param name="token">Operation deadline.</param>
    /// <returns>The verified reply.</returns>
    /// <exception cref="IOException">The provider returned malformed data.</exception>
    private async Task<MachineProviderReply> CallAsync(string action, MachineProviderRequest request, string executable, CancellationToken token)
    {
        var json = JsonSerializer.Serialize(request, MachineProviderJson.Default.MachineProviderRequest);
        if (json.Length > MaximumMessage)
        {
            throw new IOException("The machine request exceeds the provider message limit.");
        }

        var result = await _exchange(executable, action, json, token).ConfigureAwait(false);
        try
        {
            var reply = result.Length <= MaximumMessage ? JsonSerializer.Deserialize(result, MachineProviderJson.Default.MachineProviderReply) : null;
            if (reply is null || reply.Version != Version || reply.Id != request.Id)
            {
                throw new IOException("The provider returned an invalid transaction or protocol version.");
            }

            return reply;
        }
        catch (JsonException error)
        {
            throw new IOException("The provider returned malformed JSON.", error);
        }
    }
}
