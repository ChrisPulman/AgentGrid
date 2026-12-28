// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using AgentGrid.Engine.Credentials;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Tests;

/// <summary>Tests resolved credential isolation and output redaction with synthetic values.</summary>
internal sealed class SecretShieldTests
{
    /// <summary>A synthetic environment name.</summary>
    private const string Variable = "AGENTGRID_TEST_CREDENTIAL";

    /// <summary>A synthetic credential.</summary>
    private const string Secret = "synthetic-credential-value";

    /// <summary>The visible replacement.</summary>
    private const string Redacted = "[REDACTED]";

    /// <summary>Overlapping values are replaced longest first and empty values are ignored.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ScrubsActualValuesLongestFirst()
    {
        var shield = new SecretShield(new Dictionary<string, string> { [Variable] = Secret, ["SHORT"] = "synthetic", ["EMPTY"] = string.Empty });
        await Assert.That(shield.Scrub($"{Secret} synthetic safe")).IsEqualTo($"{Redacted} {Redacted} safe");
        await Assert.That(shield.Contains(Secret)).IsTrue();
        await Assert.That(shield.Contains("safe")).IsFalse();
        await Assert.That(shield.Scrub(string.Empty)).IsEqualTo(string.Empty);
    }

    /// <summary>Credentials are copied into child environment without changing arguments.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AppliesOnlyToEnvironment()
    {
        var values = new Dictionary<string, string> { [Variable] = Secret };
        var shield = new SecretShield(values);
        values[Variable] = "changed";
        var info = new ProcessStartInfo("provider", "argument");
        shield.Apply(info);
        await Assert.That(info.Environment[Variable]).IsEqualTo(Secret);
        await Assert.That(info.Arguments).IsEqualTo("argument");
        await Assert.That(shield.ToString()!.Contains(Secret, StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>Host credential names are removed regardless of casing.</summary>
    /// <param name="name">The environment name.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("AGENTGRID_SECRET_SAMPLE")]
    [Arguments("agentgrid_secret_sample")]
    [Arguments("OP_SERVICE_ACCOUNT_TOKEN")]
    [Arguments("AWS_SECRET_ACCESS_KEY")]
    [Arguments("AWS_SESSION_TOKEN")]
    [Arguments("AGENTGRID_MCP_CONNECTION")]
    internal async Task RecognizesPrivateEnvironment(string name) =>
        await Assert.That(AgentProcess.IsPrivateVariable(name)).IsTrue();

    /// <summary>Ordinary provider settings remain available.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PreservesOrdinaryEnvironment() =>
        await Assert.That(AgentProcess.IsPrivateVariable("PATH")).IsFalse();

    /// <summary>Decoded JSON strings are scrubbed even when a provider uses Unicode escapes.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ScrubsEscapedJson()
    {
        const string escapedSecret = "quote\"slash\\line\nvalue";
        var shield = new SecretShield(new Dictionary<string, string> { [Variable] = escapedSecret });
        var message = JsonSerializer.Serialize(new Dictionary<string, string> { ["text"] = escapedSecret });
        using var result = JsonDocument.Parse(shield.ScrubMessage(message));
        await Assert.That(result.RootElement.GetProperty("text").GetString()).IsEqualTo(Redacted);
        var unicodeShield = new SecretShield(new Dictionary<string, string> { [Variable] = "ABC" });
        await Assert.That(unicodeShield.ScrubMessage("{\"text\":\"\\u0041\\u0042\\u0043\"}")).IsEqualTo("{\"text\":\"[REDACTED]\"}");
    }

    /// <summary>Reading consecutive length-delimited messages uses original byte lengths.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task FramesAreConsumedBeforeRedaction()
    {
        var first = JsonSerializer.Serialize(new Dictionary<string, string> { ["text"] = Secret });
        const string second = "{\"text\":\"safe\"}";
        var framed = $"Content-Length: {Encoding.UTF8.GetByteCount(first)}\r\n\r\n{first}Content-Length: {Encoding.UTF8.GetByteCount(second)}\r\n\r\n{second}";
        var shield = new SecretShield(new Dictionary<string, string> { [Variable] = Secret });
        await using var output = new MemoryStream(Encoding.UTF8.GetBytes(framed));
        await using var process = new AgentProcess(Stream.Null, output, shield);
        await Assert.That(await process.ReadFrameAsync(CancellationToken.None)).IsTrue();
        using var document = JsonDocument.Parse(process.Line);
        await Assert.That(document.RootElement.GetProperty("text").GetString()).IsEqualTo(Redacted);
        await Assert.That(await process.ReadFrameAsync(CancellationToken.None)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(process.Line.Span)).IsEqualTo(second);
        await Assert.That(await process.ReadFrameAsync(CancellationToken.None)).IsFalse();
    }

    /// <summary>Complete JSON lines and ordinary provider notes are safe before consumers read them.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LinesAreScrubbedBeforeConsumption()
    {
        var shield = new SecretShield(new Dictionary<string, string> { [Variable] = Secret });
        await using var output = new MemoryStream("note synthetic-credential-value\n{\"text\":\"synthetic-credential-value\"}\n"u8.ToArray());
        await using var process = new AgentProcess(Stream.Null, output, shield);
        await Assert.That(await process.ReadLineAsync(CancellationToken.None)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(process.Line.Span)).IsEqualTo($"note {Redacted}");
        await Assert.That(await process.ReadMessageAsync(CancellationToken.None)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(process.Line.Span)).IsEqualTo($"{{\"text\":\"{Redacted}\"}}");
    }

    /// <summary>Credentials crossing the retained error boundary are removed before truncation.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ErrorsAreScrubbedBeforeTruncation()
    {
        const int RetainedCharacters = 2000;
        var longSecret = Secret + new string('x', RetainedCharacters);
        var shield = new SecretShield(new Dictionary<string, string> { [Variable] = longSecret });
        await using var errorBytes = new MemoryStream(Encoding.UTF8.GetBytes($"{longSecret}\n"));
        using var errors = new StreamReader(errorBytes);
        await using var process = new AgentProcess(Stream.Null, Stream.Null, shield, errors);
        await Assert.That(await process.DescribeExitAsync()).IsEqualTo(Redacted);
    }
}
