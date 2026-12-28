// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Text;
using System.Text.Json;
using AgentGrid.App.Services.Connectors;
using AgentGrid.Core.Security;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks spreadsheet scope, stable event IDs and reviewed plain-text append requests.</summary>
internal sealed class GoogleChannelTests
{
    /// <summary>The approved spreadsheet ID.</summary>
    private const string Spreadsheet = "sheet_123";

    /// <summary>The approved column.</summary>
    private const string Column = "Tasks!A:A";

    /// <summary>The immutable incoming task text.</summary>
    private const string Prompt = "Review release notes";

    /// <summary>The configured test credential.</summary>
    private static readonly string _credential = Secrets.CreateToken();

    /// <summary>Filters returned rows and produces the same identity after a repeated read.</summary>
    /// <returns>The scope and retry assertions.</returns>
    [Test]
    internal async Task ReadsApprovedColumn()
    {
        using var handler = new RecordingHandler("""{"values":[["Review release notes"],[],["[AgentGrid result] done"],[12],["unexpected","extra"]]}""");
        using var client = handler.CreateClient();
        var channel = new GoogleChannel(new(client));
        var source = Source();
        var first = await channel.ReadAsync(source, CancellationToken.None);
        var second = await channel.ReadAsync(source, CancellationToken.None);
        await Assert.That(first.Length).IsEqualTo(1);
        await Assert.That(first[0]).IsEqualTo(second[0]);
        await Assert.That(first[0].Text).IsEqualTo(Prompt);
        await Assert.That(first[0].ThreadId).IsEqualTo(Spreadsheet);
        await Assert.That(first[0].Sender).IsEqualTo(Column);
        await Assert.That(handler.Address).IsEqualTo("https://sheets.googleapis.com/v4/spreadsheets/sheet_123/values/Tasks%21A%3AA?majorDimension=ROWS&valueRenderOption=FORMATTED_VALUE");
        await Assert.That(handler.Authorization).IsEqualTo($"Bearer {_credential}");
    }

    /// <summary>Preserves formula-like output as a RAW string in the approved column.</summary>
    /// <returns>The endpoint and body assertions.</returns>
    [Test]
    internal async Task AppendsReviewedRawText()
    {
        const string text = "=IMPORTXML(\"https://example.invalid\",\"//*\")\nReviewed";
        using var handler = new RecordingHandler("{}");
        using var client = handler.CreateClient();
        var channel = new GoogleChannel(new(client));
        await channel.SendAsync(Source(), new("row-1", Spreadsheet, Column, Prompt), text, CancellationToken.None);
        await Assert.That(handler.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(handler.Address).IsEqualTo("https://sheets.googleapis.com/v4/spreadsheets/sheet_123/values/Tasks%21A%3AA:append?valueInputOption=RAW&insertDataOption=OVERWRITE");
        using var body = JsonDocument.Parse(handler.Body);
        await Assert.That(body.RootElement.GetProperty("range").GetString()).IsEqualTo(Column);
        await Assert.That(body.RootElement.GetProperty("values")[0][0].GetString()).IsEqualTo($"[AgentGrid result] {text}");
    }

    /// <summary>Refuses a target or column supplied by an incoming post.</summary>
    /// <param name="thread">The forged spreadsheet.</param>
    /// <param name="sender">The forged column.</param>
    /// <returns>The rejection assertions.</returns>
    [Test]
    [Arguments("different-sheet", Column)]
    [Arguments(Spreadsheet, "Tasks!B:B")]
    internal async Task RejectsChangedDestination(string thread, string sender)
    {
        using var handler = new RecordingHandler("{}");
        using var client = handler.CreateClient();
        var channel = new GoogleChannel(new(client));
        await Assert.That(() => channel.SendAsync(Source(), new("row-1", thread, sender, Prompt), "Reviewed", CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(handler.Count).IsZero();
    }

    /// <summary>Rejects scopes that could address another column or host.</summary>
    /// <param name="target">Spreadsheet ID.</param>
    /// <param name="range">Proposed range.</param>
    /// <returns>The scope assertions.</returns>
    [Test]
    [Arguments("https://example.invalid", Column)]
    [Arguments(Spreadsheet, "A:A")]
    [Arguments(Spreadsheet, "Tasks!A:B")]
    [Arguments(Spreadsheet, "Tasks!A1:A10")]
    internal async Task RejectsInvalidScope(string target, string range)
    {
        using var handler = new RecordingHandler("{}");
        using var client = handler.CreateClient();
        var channel = new GoogleChannel(new(client));
        var source = Source() with { Target = target, Sender = range };
        await Assert.That(() => channel.ReadAsync(source, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(handler.Count).IsZero();
    }

    /// <summary>Builds an approved test scope.</summary>
    /// <returns>The configured source.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static ChannelSource Source() => new(ChannelKind.Google, Spreadsheet, Column, _credential);

    /// <summary>Records request details without contacting Google.</summary>
    /// <param name="response">Fixture JSON.</param>
    private sealed class RecordingHandler(string response) : HttpMessageHandler
    {
        /// <summary>Gets the final address.</summary>
        internal string Address { get; private set; } = string.Empty;

        /// <summary>Gets the configured authorization.</summary>
        internal string Authorization { get; private set; } = string.Empty;

        /// <summary>Gets the request body.</summary>
        internal string Body { get; private set; } = string.Empty;

        /// <summary>Gets the request method.</summary>
        internal HttpMethod? Method { get; private set; }

        /// <summary>Gets the request count.</summary>
        internal int Count { get; private set; }

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;
            Address = request.RequestUri!.AbsoluteUri;
            Authorization = request.Headers.Authorization!.ToString();
            Method = request.Method;
            Body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            return new(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        }
    }
}
