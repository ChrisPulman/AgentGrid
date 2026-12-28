// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.Engine.Credentials;

namespace AgentGrid.Tests;

/// <summary>Tests provider routing with isolated fakes that never access real credentials.</summary>
internal sealed class SecretResolverTests
{
    /// <summary>A fake provider value.</summary>
    private const string Value = " synthetic value ";

    /// <summary>A fake keychain target.</summary>
    private const string Target = "AgentGrid synthetic target";

    /// <summary>A fake AWS identifier.</summary>
    private const string AwsReference = "agentgrid/synthetic";

    /// <summary>A fake 1Password reference.</summary>
    private const string OpReference = "op://test vault/test item/password";

    /// <summary>The AWS source.</summary>
    private const string Aws = "aws";

    /// <summary>The keychain source.</summary>
    private const string Keychain = "keychain";

    /// <summary>The 1Password source.</summary>
    private const string Op = "op";

    /// <summary>The neutral process cancellation token.</summary>
    private static readonly CancellationToken _none = CancellationToken.None;

    /// <summary>Windows keychain routing never invokes a CLI.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task WindowsUsesNativeReader()
    {
        string? actual = null;
        var result = await SecretResolver.ResolveAsync(
            Keychain,
            Target,
            true,
            false,
            UnexpectedProcess,
            reference =>
            {
                actual = reference;
                return Value;
            },
            _none);
        await Assert.That(actual).IsEqualTo(Target);
        await Assert.That(result).IsEqualTo(Value);
    }

    /// <summary>AWS responses are decoded from JSON without stripping secret whitespace.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task AwsUsesExplicitSecretStringQuery()
    {
        ProcessStartInfo? captured = null;
        var result = await SecretResolver.ResolveAsync(
            Aws,
            AwsReference,
            OperatingSystem.IsWindows(),
            OperatingSystem.IsMacOS(),
            (start, _) =>
            {
                captured = start;
                return Task.FromResult("\" synthetic value \"");
            },
            UnexpectedNative,
            _none);
        await Assert.That(result).IsEqualTo(Value);
        await Assert.That(captured!.ArgumentList[0]).IsEqualTo("secretsmanager");
        await Assert.That(captured.ArgumentList[3]).IsEqualTo(AwsReference);
        await Assert.That(captured.ArgumentList[5]).IsEqualTo("SecretString");
        await Assert.That(captured.ArgumentList[7]).IsEqualTo("json");
        await Assert.That(captured.UseShellExecute).IsFalse();
        await Assert.That(Path.IsPathFullyQualified(captured.FileName)).IsTrue();
        await Assert.That(captured.RedirectStandardError).IsTrue();
    }

    /// <summary>1Password receives an exact secret reference as one argument.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task OnePasswordPreservesReferenceAndWhitespace()
    {
        ProcessStartInfo? captured = null;
        var result = await SecretResolver.ResolveAsync(
            Op,
            OpReference,
            true,
            false,
            (start, _) =>
            {
                captured = start;
                return Task.FromResult(Value);
            },
            UnexpectedNative,
            _none);
        await Assert.That(captured!.ArgumentList[0]).IsEqualTo("read");
        await Assert.That(captured.ArgumentList[1]).IsEqualTo("--no-newline");
        await Assert.That(captured.ArgumentList[2]).IsEqualTo(OpReference);
        await Assert.That(result).IsEqualTo(Value);
    }

    /// <summary>MacOS searches the service and removes exactly the CLI framing newline.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task MacUsesGenericPasswordService()
    {
        ProcessStartInfo? captured = null;
        var result = await SecretResolver.ResolveAsync(
            Keychain,
            Target,
            false,
            true,
            (start, _) =>
            {
                captured = start;
                return Task.FromResult($"{Value}\n\n");
            },
            UnexpectedNative,
            _none);
        await Assert.That(captured!.ArgumentList[0]).IsEqualTo("find-generic-password");
        await Assert.That(captured.ArgumentList[2]).IsEqualTo(Target);
        await Assert.That(captured.WorkingDirectory).IsEqualTo("/");
        await Assert.That(result).IsEqualTo($"{Value}\n");
    }

    /// <summary>Linux looks up the explicitly documented service attribute.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task LinuxUsesServiceAttribute()
    {
        ProcessStartInfo? captured = null;
        var result = await SecretResolver.ResolveAsync(
            Keychain,
            Target,
            false,
            false,
            (start, _) =>
            {
                captured = start;
                return Task.FromResult(Value);
            },
            UnexpectedNative,
            _none);
        await Assert.That(captured!.ArgumentList[0]).IsEqualTo("lookup");
        await Assert.That(captured.ArgumentList[1]).IsEqualTo("service");
        await Assert.That(captured.ArgumentList[2]).IsEqualTo(Target);
        await Assert.That(result).IsEqualTo(Value);
    }

    /// <summary>Malformed references fail before either external boundary is called.</summary>
    /// <param name="source">The malformed provider.</param>
    /// <param name="reference">The malformed reference.</param>
    /// <returns>The test task.</returns>
    [Test]
    [Arguments(Aws, "--profile=other")]
    [Arguments(Aws, "file:///tmp/other")]
    [Arguments(Aws, "contains space")]
    [Arguments(Keychain, "")]
    [Arguments(Keychain, "bad\nreference")]
    [Arguments(Op, "op://vault/item")]
    [Arguments(Op, "op://vault//field")]
    [Arguments(Op, "op://vault/item/field?attribute=otp")]
    [Arguments("unsupported", "reference")]
    internal async Task InvalidReferencesAreRejected(string source, string reference) =>
        await Assert.That(() => SecretResolver.ResolveAsync(source, reference, true, false, UnexpectedProcess, UnexpectedNative, _none)).Throws<ArgumentException>();

    /// <summary>Empty, missing, binary, and malformed AWS responses are rejected.</summary>
    /// <param name="response">The fake CLI response.</param>
    /// <returns>The test task.</returns>
    [Test]
    [Arguments("null")]
    [Arguments("\"\"")]
    [Arguments("\"   \"")]
    [Arguments("{}")]
    [Arguments("not json")]
    internal async Task InvalidAwsResponsesAreRejected(string response) =>
        await Assert.That(() => SecretResolver.ResolveAsync(Aws, AwsReference, true, false, (_, _) => Task.FromResult(response), UnexpectedNative, _none)).Throws<InvalidOperationException>();

    /// <summary>Provider failures never expose their output through exception messages or inner exceptions.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task ProviderErrorsAreSanitized()
    {
        Exception? caught = null;
        try
        {
            _ = await SecretResolver.ResolveAsync(Op, OpReference, true, false, static (_, _) => throw new IOException(Value), UnexpectedNative, _none);
        }
        catch (InvalidOperationException exception)
        {
            caught = exception;
        }

        await Assert.That(caught).IsNotNull();
        await Assert.That(caught!.Message).IsEqualTo("The configured credential could not be resolved.");
        await Assert.That(caught.InnerException).IsNull();
    }

    /// <summary>Cancellation stops before any secret is read.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task CanceledRequestDoesNotReadSecrets()
    {
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        await Assert.That(() => SecretResolver.ResolveAsync(Keychain, Target, true, false, UnexpectedProcess, UnexpectedNative, canceled.Token)).Throws<OperationCanceledException>();
    }

    /// <summary>Cancellation during provider execution cannot return a credential.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task CancellationDuringReadIsPreserved()
    {
        using var cancellation = new CancellationTokenSource();
        await Assert.That(() => SecretResolver.ResolveAsync(
            Op,
            OpReference,
            true,
            false,
            async (_, _) =>
            {
                await cancellation.CancelAsync();
                return Value;
            },
            UnexpectedNative,
            cancellation.Token)).Throws<OperationCanceledException>();
    }

    /// <summary>The configured reference bound is enforced before accessing a provider.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task OversizedReferenceIsRejected()
    {
        const int TooLong = 2049;
        await Assert.That(static () => SecretResolver.ResolveAsync(Keychain, new('x', TooLong), true, false, UnexpectedProcess, UnexpectedNative, _none)).Throws<ArgumentException>();
    }

    /// <summary>Complete AWS ARNs are accepted as single arguments.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task CompleteAwsArnIsAccepted()
    {
        const string Arn = "arn:aws:secretsmanager:us-east-1:123456789012:secret:agentgrid-synthetic";
        var result = await SecretResolver.ResolveAsync(Aws, Arn, true, false, static (_, _) => Task.FromResult("\"synthetic\""), UnexpectedNative, _none);
        await Assert.That(result).IsEqualTo("synthetic");
    }

    /// <summary>Empty native values fail the same validation as CLI values.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task EmptyKeychainValueIsRejected() =>
        await Assert.That(static () => SecretResolver.ResolveAsync(Keychain, Target, true, false, UnexpectedProcess, static _ => string.Empty, _none)).Throws<InvalidOperationException>();

    /// <summary>Oversized values are rejected even through a provider seam.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task OversizedValueIsRejected()
    {
        const int TooLong = 131_073;
        await Assert.That(static () => SecretResolver.ResolveAsync(Keychain, Target, true, false, UnexpectedProcess, static _ => new string('x', TooLong), _none)).Throws<InvalidOperationException>();
    }

    /// <summary>Prevents accidental process access in native-only tests.</summary>
    /// <param name="start">The unused invocation.</param>
    /// <param name="token">The unused cancellation token.</param>
    /// <returns>Never returns normally.</returns>
    /// <exception cref="InvalidOperationException">A forbidden provider boundary was invoked.</exception>
    private static Task<string> UnexpectedProcess(ProcessStartInfo start, CancellationToken token) => throw new InvalidOperationException("Unexpected provider boundary.");

    /// <summary>Prevents accidental keychain access in process-only tests.</summary>
    /// <param name="reference">The unused reference.</param>
    /// <returns>Never returns normally.</returns>
    /// <exception cref="InvalidOperationException">A forbidden provider boundary was invoked.</exception>
    private static string UnexpectedNative(string reference) => throw new InvalidOperationException("Unexpected provider boundary.");
}
