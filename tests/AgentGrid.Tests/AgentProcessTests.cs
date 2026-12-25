// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Tests;

/// <summary>Tests the connection to the program of an agent.</summary>
internal sealed class AgentProcessTests
{
    /// <summary>A text that is larger than the buffer.</summary>
    private const int LongText = 40_000;

    /// <summary>How long to wait for an agent that says nothing.</summary>
    private static readonly TimeSpan _short = TimeSpan.FromMilliseconds(200);

    /// <summary>The wait for a program that runs but says nothing can end at any time.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [NotInParallel]
    internal async Task SilentProgramIsGivenUp()
    {
        // This program reads until its input ends and says nothing before, on every system.
        var agent = new AgentSpec("silent", AgentKind.Copilot, "Silent", "sort", new Dictionary<string, string>());
        using var stop = new CancellationTokenSource(_short);
        await using var process = AgentProcess.Start(agent, Path.GetTempPath(), []);
        await Assert.That(async () => await process.ReadFrameAsync(stop.Token)).Throws<OperationCanceledException>();
    }

    /// <summary>Texts with a length are read whole, also when they are larger than the buffer, and a notice before the first one does no harm.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task TextsWithALengthAreRead()
    {
        string[] texts = ["{}", new string('ä', LongText), "\n\r\n", new string('x', LongText)];
        var output = new MemoryStream();
        output.Write("A new version is there.\n\n"u8);
        foreach (var text in texts)
        {
            output.Write(Encoding.UTF8.GetBytes($"Content-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(text)}\r\n\r\n{text}"));
        }

        output.Write("Content-Length: 9\r\n\r\ncut"u8);
        output.Position = 0;
        await using var process = new AgentProcess(Stream.Null, output);
        foreach (var text in texts)
        {
            await Assert.That(await process.ReadFrameAsync(CancellationToken.None)).IsTrue();
            await Assert.That(Encoding.UTF8.GetString(process.Line.Span) == text).IsTrue();
        }

        await Assert.That(await process.ReadFrameAsync(CancellationToken.None)).IsFalse();
    }

    /// <summary>The length of a text counts its bytes, not its letters.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task TextsAreWrittenWithTheirLength()
    {
        var input = new MemoryStream();
        await using (var process = new AgentProcess(input, Stream.Null))
        {
            await process.WriteFrameAsync("Grüße", static (writer, text) => writer.WriteString("text"u8, text), CancellationToken.None);
        }

        var parts = Encoding.UTF8.GetString(input.ToArray()).Split("\r\n\r\n");
        await Assert.That(parts[0]).IsEqualTo($"Content-Length: {Encoding.UTF8.GetByteCount(parts[1])}");
        using var document = JsonDocument.Parse(parts[1]);
        await Assert.That(document.RootElement.GetProperty("text").GetString()).IsEqualTo("Grüße");
    }
}
