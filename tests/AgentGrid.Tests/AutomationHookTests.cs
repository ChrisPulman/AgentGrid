// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
using AgentGrid.App.Services.Automation;

namespace AgentGrid.Tests;

/// <summary>Offline webhook authentication and signed payload boundary tests.</summary>
internal sealed class AutomationHookTests
{
    /// <summary>A minimal signed issue event.</summary>
    private const string Issue = """{"action":"opened","repository":{"full_name":"ChrisPulman/AgentGrid"},"issue":{"number":63}}""";

    /// <summary>The offline fixture signing key.</summary>
    private const string Secret = "test-secret";

    /// <summary>The offline fixture issue number.</summary>
    private const int IssueNumber = 63;

    /// <summary>The offline fixture pull request number.</summary>
    private const int PullRequestNumber = 7;

    /// <summary>The signed pull request event header.</summary>
    private const string PullRequestEvent = "pull_request";

    /// <summary>The signed check event header.</summary>
    private const string CheckEvent = "check_run";

    /// <summary>Issues retain only the bounded routing fields.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SignedIssueIsRead()
    {
        var request = Signed(Issue);
        var data = HookValidator.Read(request, Secret);
        await Assert.That(data.Repository).IsEqualTo("ChrisPulman/AgentGrid");
        await Assert.That(data.Action).IsEqualTo("opened");
        await Assert.That(data.Number).IsEqualTo(IssueNumber);
        await Assert.That(data.Commit).IsEqualTo(string.Empty);
        await Assert.That(data.Digest).IsEqualTo(Convert.ToHexStringLower(SHA256.HashData(request.Body)));
    }

    /// <summary>Reissuing an identical signed body under a new delivery ID keeps its digest.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DigestDoesNotTrustDeliveryId()
    {
        var request = Signed(Issue);
        var original = HookValidator.Read(request, Secret);
        var replay = HookValidator.Read(request with { Delivery = Guid.NewGuid().ToString("D") }, Secret);
        await Assert.That(replay.Digest).IsEqualTo(original.Digest);
    }

    /// <summary>Only matching signatures authorize content parsing.</summary>
    /// <param name="signature">The malformed or incorrect header.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("sha1=0000000000000000000000000000000000000000")]
    [Arguments("sha256=zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    [Arguments("sha256=0000000000000000000000000000000000000000000000000000000000000000")]
    internal async Task BadSignatureFails(string signature)
    {
        var failed = false;
        try
        {
            _ = HookValidator.Read(Signed(Issue) with { Signature = signature }, Secret);
        }
        catch (UnauthorizedAccessException)
        {
            failed = true;
        }

        await Assert.That(failed).IsTrue();
    }

    /// <summary>Signed but malformed or ambiguous data is rejected.</summary>
    /// <param name="body">The signed invalid JSON payload.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("null")]
    [Arguments("{")]
    [Arguments("""{"action":"opened","action":"closed","repository":{"full_name":"a/b"},"issue":{"number":1}}""")]
    [Arguments("""{"action":"opened","repository":{"full_name":"../b"},"issue":{"number":1}}""")]
    [Arguments("""{"action":"opened","repository":{"full_name":"a/b"},"issue":{"number":"1"}}""")]
    [Arguments("""{"action":"opened","repository":{"full_name":"a/b"},"issue":{"number":0}}""")]
    [Arguments("""{"action":"opened","repository":{"full_name":"a/b"},"issue":{"number":2147483648}}""")]
    [Arguments("""{"action":"opened","repository":{"full_name":"a/b"},"issue":{"number":1,"pull_request":{}}}""")]
    [Arguments("""{"action":"opened","repository":{"full_name":"a/b"},"pull_request":{"number":1},"number":1}""")]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal Task InvalidContentFails(string body) => Invalid(Signed(body));

    /// <summary>Header values are bounded and event names cannot relabel signed payloads.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InvalidHeadersFail()
    {
        await Invalid(Signed(Issue) with { Delivery = "not-a-uuid" });
        await Invalid(Signed(Issue) with { Event = PullRequestEvent });
        await Invalid(Signed(Issue) with { Event = "unsupported" });
        await Invalid(Signed(Issue) with { Body = new byte[HookValidator.MaxBytes + 1] });
    }

    /// <summary>A pull request must agree with its signed top-level number.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PullRequestNumbersMustAgree()
    {
        const string body = "{\"action\":\"opened\",\"repository\":{\"full_name\":\"a/b\"},\"number\":7,"
            + "\"pull_request\":{\"number\":7,\"head\":{\"sha\":\"0123456789012345678901234567890123456789\"}}}";
        var data = HookValidator.Read(Signed(body, PullRequestEvent), Secret);
        await Assert.That(data.Number).IsEqualTo(PullRequestNumber);
        await Assert.That(data.Commit).IsEqualTo("0123456789012345678901234567890123456789");
        await Invalid(Signed(body.Replace("\"number\":7,\"head\"", "\"number\":8,\"head\"", StringComparison.Ordinal), PullRequestEvent));
        await Invalid(Signed(body.Replace("\"head\":", "\"missing\":", StringComparison.Ordinal), PullRequestEvent));
    }

    /// <summary>Completed checks use check_run fields and reject incomplete check actions.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CheckRunUsesSignedFields()
    {
        const string body = "{\"action\":\"completed\",\"repository\":{\"full_name\":\"a/b\"},\"check_run\":{\"status\":\"completed\","
            + "\"head_sha\":\"0123456789012345678901234567890123456789\",\"name\":\"build / windows\",\"conclusion\":\"success\"}}";
        var data = HookValidator.Read(Signed(body, CheckEvent), Secret);
        await Assert.That(data.Check).IsEqualTo("build / windows");
        await Assert.That(data.Conclusion).IsEqualTo("success");
        await Assert.That(data.Number).IsEqualTo(0);
        await Invalid(Signed(body.Replace("completed", "created", StringComparison.Ordinal), CheckEvent));
        await Invalid(Signed(body.Replace("success", "unknown", StringComparison.Ordinal), CheckEvent));
    }

    /// <summary>Signs fixture JSON with the offline test key.</summary>
    /// <param name="body">The fixture payload.</param>
    /// <param name="eventName">The fixture event type.</param>
    /// <returns>A signed delivery.</returns>
    private static HookRequest Signed(string body, string eventName = "issues")
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var signature = HMACSHA256.HashData("test-secret"u8, bytes);
        return new(Guid.NewGuid(), Guid.NewGuid().ToString("D"), eventName, $"sha256={Convert.ToHexStringLower(signature)}", bytes);
    }

    /// <summary>Asserts that a signed delivery fails content validation.</summary>
    /// <param name="request">The delivery.</param>
    /// <returns>The test assertion.</returns>
    private static async Task Invalid(HookRequest request)
    {
        var failed = false;
        try
        {
            _ = HookValidator.Read(request, Secret);
        }
        catch (InvalidDataException)
        {
            failed = true;
        }

        await Assert.That(failed).IsTrue();
    }
}
