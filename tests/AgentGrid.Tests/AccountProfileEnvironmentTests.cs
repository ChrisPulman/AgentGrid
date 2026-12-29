// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Tests;

/// <summary>Verifies account selection without changing the host environment or starting providers.</summary>
internal sealed class AccountProfileEnvironmentTests
{
    /// <summary>The profile identifier.</summary>
    private const string ProfileId = "profile";

    /// <summary>The shared executable.</summary>
    private const string CodexProgram = "codex";

    /// <summary>The provider home variable.</summary>
    private const string CodexHome = "CODEX_HOME";

    /// <summary>The provider API key variable.</summary>
    private const string OpenAiKey = "OPENAI_API_KEY";

    /// <summary>A synthetic inherited token.</summary>
    private const string InheritedValue = "inherited";

    /// <summary>An unrelated environment value.</summary>
    private const string PreservedValue = "preserved";

    /// <summary>A synthetic existing token.</summary>
    private const string ExistingValue = "existing";

    /// <summary>The number of independent profiles.</summary>
    private const int ProfileCount = 2;

    /// <summary>Managed Codex profiles keep their dedicated home and unrelated environment.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CodexProfileSelectsSavedAccount()
    {
        var home = Path.Combine(Path.GetTempPath(), "codex-account");
        var agent = new AgentSpec(ProfileId, AgentKind.Codex, "Work", CodexProgram, new Dictionary<string, string> { [CodexHome] = home }) { IsAccountProfile = true };
        var start = new ProcessStartInfo();
        start.Environment[OpenAiKey] = InheritedValue;
        start.Environment["CODEX_AUTH_PATH"] = "inherited.json";
        start.Environment["PATH"] = PreservedValue;
        AgentEnvironment.Apply(start, agent);
        await Assert.That(start.Environment.ContainsKey(OpenAiKey)).IsFalse();
        await Assert.That(start.Environment.ContainsKey("CODEX_AUTH_PATH")).IsFalse();
        await Assert.That(start.Environment[CodexHome]).IsEqualTo(home);
        await Assert.That(start.Environment["PATH"]).IsEqualTo(PreservedValue);
    }

    /// <summary>Claude profiles remove inherited provider selection and tokens.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ClaudeProfileSelectsSavedAccount()
    {
        var home = Path.Combine(Path.GetTempPath(), "claude-account");
        var agent = new AgentSpec(ProfileId, AgentKind.Claude, "Work", "claude", new Dictionary<string, string> { ["CLAUDE_CONFIG_DIR"] = home }) { IsAccountProfile = true, IsCatalogCheck = true };
        var start = new ProcessStartInfo();
        start.Environment["ANTHROPIC_API_KEY"] = InheritedValue;
        start.Environment["CLAUDE_CODE_OAUTH_TOKEN"] = InheritedValue;
        start.Environment["CLAUDE_CODE_USE_BEDROCK"] = "1";
        start.Environment["HTTP_PROXY"] = PreservedValue;
        AgentEnvironment.Apply(start, agent);
        await Assert.That(start.Environment.ContainsKey("ANTHROPIC_API_KEY")).IsFalse();
        await Assert.That(start.Environment.ContainsKey("CLAUDE_CODE_OAUTH_TOKEN")).IsFalse();
        await Assert.That(start.Environment.ContainsKey("CLAUDE_CODE_USE_BEDROCK")).IsFalse();
        await Assert.That(start.Environment["CLAUDE_CONFIG_DIR"]).IsEqualTo(home);
        await Assert.That(start.Environment["HTTP_PROXY"]).IsEqualTo(PreservedValue);
    }

    /// <summary>Existing hand configured and cloud accounts retain their authentication.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ExistingAccountsKeepAuthentication()
    {
        var agent = new AgentSpec(ExistingValue, AgentKind.Codex, "Existing", CodexProgram, new Dictionary<string, string>());
        var start = new ProcessStartInfo();
        start.Environment[OpenAiKey] = ExistingValue;
        AgentEnvironment.Apply(start, agent);
        await Assert.That(start.Environment[OpenAiKey]).IsEqualTo(ExistingValue);
        AgentEnvironment.Apply(start, agent with { IsAccountProfile = true, Cloud = "cloud" });
        await Assert.That(start.Environment[OpenAiKey]).IsEqualTo(ExistingValue);
    }

    /// <summary>A malformed managed profile cannot silently use the host account.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ManagedAccountRequiresDedicatedHome()
    {
        var agent = new AgentSpec(ProfileId, AgentKind.Codex, "Work", CodexProgram, new Dictionary<string, string>()) { IsAccountProfile = true };
        await Assert.That(() => AgentEnvironment.Apply(new(), agent)).Throws<InvalidOperationException>();
    }

    /// <summary>Two profiles sharing one executable remain independently addressable.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SharedExecutableProfilesHaveDistinctIdentifiers()
    {
        var first = new LocalAgent
        {
            Kind = AgentKind.Codex,
            Name = "Work",
            Path = CodexProgram,
            IsAccountProfile = true,
            Environment = new() { [CodexHome] = Path.Combine(Path.GetTempPath(), "first") },
        };
        var second = first with { Environment = new() { [CodexHome] = Path.Combine(Path.GetTempPath(), "second") } };
        var found = AgentLocator.FindAll(new NodeSettings { Agents = [first, second] }, []);
        await Assert.That(found.Count).IsEqualTo(ProfileCount);
        await Assert.That(found[0].IsAccountProfile).IsTrue();
        await Assert.That(found[0].Id == found[1].Id).IsFalse();
    }
}
