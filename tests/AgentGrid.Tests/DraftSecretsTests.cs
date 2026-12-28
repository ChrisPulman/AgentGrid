// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Core.Security;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks local secret detection, safe feedback, and explicit redaction.</summary>
internal sealed class DraftSecretsTests
{
    /// <summary>The placeholder substituted for a credential.</summary>
    private const string Redacted = "[REDACTED]";

    /// <summary>The generated letter count for synthetic credential values.</summary>
    private const int SyntheticLetters = 32;

    /// <summary>The exact suffix length for an AWS access identifier.</summary>
    private const int AwsSuffixLength = 16;

    /// <summary>The delimiter width for a private key envelope.</summary>
    private const int DelimiterWidth = 5;

    /// <summary>Gets generated test material that has no connection to a real credential.</summary>
    private static string SyntheticValue => $"{new string('a', SyntheticLetters)}0123456789";

    /// <summary>Gets a synthetic provider token used only in memory.</summary>
    private static string Token => $"ghp_{SyntheticValue}";

    /// <summary>Recognizable provider prefixes and explicit assignments are blocked.</summary>
    /// <param name="prefix">The provider or assignment prefix.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("ghp_")]
    [Arguments("sk-proj-")]
    [Arguments("github_pat_")]
    [Arguments("xoxb-")]
    [Arguments("AWS_SECRET_ACCESS_KEY=")]
    [Arguments("OP_SERVICE_ACCOUNT_TOKEN=")]
    [Arguments("MCP_ACCESS_TOKEN=")]
    [Arguments("Authorization: Bearer ")]
    [Arguments("client_secret = ")]
    internal async Task RecognizesConcreteCredentials(string prefix) => await Assert.That(DraftSecrets.Contains(prefix + SyntheticValue)).IsTrue();

    /// <summary>Generated AWS identifiers and private key envelopes are blocked.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RecognizesIdentifiersAndKeyPayloads()
    {
        var identifier = $"AKIA{new string('A', AwsSuffixLength)}";
        var delimiter = new string('-', DelimiterWidth);
        var header = $"{delimiter}BEGIN PRIVATE KEY{delimiter}";
        var key = $"{header}\n{SyntheticValue}\n{delimiter}END PRIVATE KEY{delimiter}";
        await Assert.That(DraftSecrets.Contains(identifier)).IsTrue();
        await Assert.That(DraftSecrets.Contains(key)).IsTrue();
        await Assert.That(DraftSecrets.Contains($"{header} is the header to look for.")).IsFalse();
    }

    /// <summary>Code and references to secrets do not cause warnings.</summary>
    /// <param name="text">The safe draft.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("Use API_KEY from the environment; do not paste its value.")]
    [Arguments("api_key = Environment.GetEnvironmentVariable(\"API_KEY\");")]
    [Arguments("password = configuration.SufficientlyLongPropertyName;")]
    [Arguments("client_secret=${MY_LONG_ENVIRONMENT_VARIABLE}")]
    [Arguments("ghp_<your-token> and sk-proj-EXAMPLE")]
    internal async Task AllowsReferencesAndCode(string? text) => await Assert.That(DraftSecrets.Contains(text)).IsFalse();

    /// <summary>Stashing preserves the composer and writes no secret metadata.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RefusesRetentionAndSupportsReviewedRedaction()
    {
        using var folder = new TestFolder();
        using var composer = new ComposerViewModel(folder.Path) { Prompt = $"Review this {Token} safely." };
        composer.Drafts.Stash();
        await Assert.That(composer.Drafts.Items).IsEmpty();
        await Assert.That(composer.Prompt).Contains(Token);
        await Assert.That(composer.Drafts.Status).IsEqualTo(ComposerViewModel.SecretWarning);
        await Assert.That(composer.SecretStatus).DoesNotContain(Token);
        composer.RedactSecrets();
        await Assert.That(composer.HasSecrets).IsFalse();
        await Assert.That(composer.Prompt).IsEqualTo($"Review this {Redacted} safely.");
        composer.Drafts.Stash();
        await Assert.That(composer.Drafts.Items.Length).IsEqualTo(1);
        await Assert.That(composer.Drafts.Items[0].Prompt).Contains(Redacted);
    }

    /// <summary>Redaction removes concrete unquoted assignments and bearer credentials.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RedactsAssignmentsAndBearerValues()
    {
        var content = $"AWS_SECRET_ACCESS_KEY={SyntheticValue}\nAuthorization: Bearer {SyntheticValue}";
        var result = DraftSecrets.Redact(content);
        await Assert.That(result).IsEqualTo($"{Redacted}\n{Redacted}");
        await Assert.That(DraftSecrets.Contains(result)).IsFalse();
    }

    /// <summary>A large secret paste remains editable instead of becoming a persisted attachment.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SecretPasteDoesNotCreateTemporaryFile()
    {
        const int LargePasteLength = 9_000;
        using var folder = new TestFolder();
        using var composer = new ComposerViewModel(folder.Path);
        await Assert.That(composer.TryAddText(new string(' ', LargePasteLength) + Token)).IsFalse();
        await Assert.That(composer.Attachments).IsEmpty();
        await Assert.That(Directory.GetFiles(folder.Path)).IsEmpty();
    }
}
