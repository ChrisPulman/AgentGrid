// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;
using AgentGrid.Engine.Browser;

namespace AgentGrid.Tests;

/// <summary>Checks the security boundary between a reply and its trusted broker document.</summary>
internal sealed class ReplyFrameTests
{
    /// <summary>Attribute delimiters and closing script tags remain inside the opaque child.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    internal async Task EncodesUntrustedHtml()
    {
        const string hostile = "\"><script>parent.pwned=true</script><iframe sandbox='allow-same-origin'>";
        var document = ReplyFrame.Build(hostile, string.Empty, false);
        var child = Child(document);
        await Assert.That(child.EndsWith($"{hostile}</body></html>", StringComparison.Ordinal)).IsTrue();
        await Assert.That(document.Contains(hostile, StringComparison.Ordinal)).IsFalse();
        await Assert.That(document.Contains("sandbox=\"allow-scripts\"", StringComparison.Ordinal)).IsTrue();
        await Assert.That(child.IndexOf("Content-Security-Policy", StringComparison.Ordinal) < child.IndexOf(hostile, StringComparison.Ordinal)).IsTrue();
        await Assert.That(child.Contains("connect-src 'none'; frame-src 'none'", StringComparison.Ordinal)).IsTrue();
        await Assert.That(document.IndexOf("addEventListener('message'", StringComparison.Ordinal)
            < document.IndexOf("frame.srcdoc = html", StringComparison.Ordinal)).IsTrue();
    }

    /// <summary>Tool output cannot terminate the trusted broker script.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    internal async Task EncodesToolResults()
    {
        var document = ReplyFrame.Build("<p>Reply</p>", "{\"text\":\"</script><script>pwned=true</script>\"}", true);
        await Assert.That(document.Contains("</script><script>pwned", StringComparison.Ordinal)).IsFalse();
        await Assert.That(document.Contains("\\\\u003C/script\\\\u003E", StringComparison.Ordinal)).IsTrue();
        await Assert.That(document.Contains("),true);", StringComparison.Ordinal)).IsTrue();
    }

    /// <summary>Only JSON objects are exposed as tool results.</summary>
    /// <param name="result">Unusable result text.</param>
    /// <returns>The assertion task.</returns>
    [Test]
    [Arguments("")]
    [Arguments("not JSON")]
    [Arguments("[1,2]")]
    [Arguments("null")]
    internal async Task DiscardsInvalidResult(string result)
    {
        var document = ReplyFrame.Build(string.Empty, result, false);
        await Assert.That(document).IsEqualTo(ReplyFrame.Build(string.Empty, string.Empty, false));
    }

    /// <summary>Reads the first JSON argument of the trusted broker invocation.</summary>
    /// <param name="document">The generated host document.</param>
    /// <returns>The decoded opaque child document.</returns>
    private static string Child(string document)
    {
        const string invocation = "})(";
        var start = document.IndexOf(invocation, StringComparison.Ordinal) + invocation.Length;
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(document[start..]));
        using var parsed = JsonDocument.ParseValue(ref reader);
        return parsed.RootElement.GetString()!;
    }
}
