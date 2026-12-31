// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests bounded explicit imports without touching user histories.</summary>
internal sealed class SessionImportTests
{
    /// <summary>A synthetic visible fact.</summary>
    private const string SessionFile = "session.jsonl";

    /// <summary>The native session fixture marker.</summary>
    private const string SessionMarker = "@session";

    /// <summary>The visible fact fixture marker.</summary>
    private const string FactMarker = "@fact";

    /// <summary>The prefix identifying excluded records.</summary>
    private const string PrivateMarker = "private";

    /// <summary>The visible synthetic fact.</summary>
    private const string Fact = "Observatory panels use cobalt ceramic insulation.";

    /// <summary>Host path semantics apply even on a Master running a different operating system.</summary>
    /// <param name="runtime">The originating runtime.</param>
    /// <param name="project">The configured project folder.</param>
    /// <param name="source">The session path.</param>
    /// <param name="expected">Whether the paths represent the same workspace.</param>
    /// <returns>The assertion.</returns>
    [Test]
    [Arguments("win-x64", @"C:\Work\App", "c:/work/app/", true)]
    [Arguments("win-x64", @"C:\Work\App", @"\\?\C:\Work\App", true)]
    [Arguments("win-arm64", @"\\build\repo\App", @"\\?\UNC\build\repo\app\", true)]
    [Arguments("win-x64", @"C:\Work\App", @"C:\Work\App2", false)]
    [Arguments("win-x64", @"C:\Work\App", @"\\?\C:\Work\App.", false)]
    [Arguments("win-x64", @"C:\Work\App", @"C:\Work\other\..\App", false)]
    [Arguments("win-x64", "C:App", "C:App", false)]
    [Arguments("linux-x64", "/work/App/", "/work/App", true)]
    [Arguments("linux-x64", "/work/App", "/work/app", false)]
    [Arguments("linux-x64", "/work/App", @"/work\App", false)]
    [Arguments("osx-arm64", "relative", "relative", false)]
    internal async Task WorkspaceUsesOriginatingRuntime(string runtime, string project, string source, bool expected) =>
        await Assert.That(SessionWorkspace.Matches(runtime, project, source)).IsEqualTo(expected);

    /// <summary>Unknown blocks and private reasoning never reach imported text.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ClaudePreviewRetainsOnlyVisibleMessages()
    {
        using var folder = new TestFolder();
        var session = Guid.NewGuid();
        var path = Path.Combine(folder.Path, SessionFile);
        var source = """
            {"type":"user","isMeta":true,"message":{"role":"user","content":"private instructions"}}
            {"type":"user","isCompactSummary":true,"message":{"role":"user","content":"private summary"}}
            {"type":"user","isSidechain":true,"message":{"role":"user","content":"private worker"}}
            {"type":"user","message":{"role":"assistant","content":"private mismatched role"}}
            {"type":"user","sessionId":"@session","cwd":"workspace","message":{"role":"user","content":"@fact"}}
            {"type":"assistant","sessionId":"@session","message":{"role":"assistant","content":[{"type":"thinking","thinking":"private reasoning"},{"type":"text","text":"Visible response."}]}}
            {"type":"user","sessionId":"@session","message":{"role":"user","content":[{"type":"tool_result","content":"private tool result"}]}}
            """.Replace(SessionMarker, session.ToString(), StringComparison.Ordinal).Replace(FactMarker, Fact, StringComparison.Ordinal);
        await File.WriteAllTextAsync(path, source);
        var imported = await SessionImporter.PreviewAsync(path, Origin(AgentKind.Claude), default);
        await Assert.That(imported.Length).IsEqualTo(1);
        await Assert.That(imported[0].HasNativeSession).IsTrue();
        await Assert.That(imported[0].Text).Contains(Fact);
        await Assert.That(imported[0].Text).Contains("Visible response.");
        await Assert.That(imported[0].Text).DoesNotContain(PrivateMarker);
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(source);
    }

    /// <summary>Codex metadata and visible messages yield an account-scoped stable identity.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CodexIdentityIncludesHostAccountAndProject()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, "rollout.jsonl");
        var session = Guid.NewGuid();
        await File.WriteAllTextAsync(path, """
            {"type":"session_meta","payload":{"id":"@session","cwd":"workspace"}}
            {"type":"response_item","payload":{"type":"message","role":"user","content":[{"type":"input_text","text":"@fact"}]}}
            {"type":"response_item","payload":{"type":"reasoning","summary":"private reasoning"}}
            """.Replace(SessionMarker, session.ToString(), StringComparison.Ordinal).Replace(FactMarker, Fact, StringComparison.Ordinal));
        var origin = Origin(AgentKind.Codex);
        var first = await SessionImporter.PreviewAsync(path, origin, default);
        var again = await SessionImporter.PreviewAsync(path, origin, default);
        await Assert.That(first[0].Id).IsEqualTo(again[0].Id);
        await Assert.That(first[0].SessionId).IsEqualTo(session.ToString());
        await Assert.That(first[0].Id).IsNotEqualTo(SessionImporter.Identity(origin with { HostId = Guid.NewGuid() }, session.ToString()));
        await Assert.That(first[0].Id).IsNotEqualTo(SessionImporter.Identity(origin with { InstallationId = "other" }, session.ToString()));
        await Assert.That(first[0].Id).IsNotEqualTo(SessionImporter.Identity(origin with { ProjectId = Guid.NewGuid() }, session.ToString()));
        await Assert.That(first[0].Text).DoesNotContain(PrivateMarker);
    }

    /// <summary>Codex role labels can include injected agent instructions and workspace details.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CodexUsesPerBlockAttribution()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SessionFile);
        const string data = """
            {"type":"response_item","payload":{"type":"message","role":"user","content":[
              {"type":"input_text","text":"private instructions"},
              {"type":"input_text","text":"private environment"},
              {"type":"input_text","text":"Visible question"},
              {"type":"input_text","text":"private unmatched block"}],
              "internal_chat_message_metadata_passthrough":{"content_item_kinds":["agents_md.instructions","environments.environment_context","user.text"]}}}
            """;
        await File.WriteAllTextAsync(path, data.ReplaceLineEndings(string.Empty));
        var records = await SessionImporter.PreviewAsync(path, Origin(AgentKind.Codex), default);
        await Assert.That(records[0].Title).IsEqualTo("Visible question");
        await Assert.That(records[0].Text).DoesNotContain(PrivateMarker);
    }

    /// <summary>A preview is not a retention decision and reimport updates the same retained record.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RetentionIsExplicitAndReimportIsDeduplicated()
    {
        using var folder = new TestFolder();
        var account = Account();
        var path = Path.Combine(folder.Path, SessionFile);
        await WriteClaudeAsync(path, Guid.NewGuid());
        ImportedSession[] retained = [];
        var clock = new ManualTime();
        var model = new SessionLibraryViewModel(
            [],
            () => [account],
            static () => Guid.Empty,
            value => retained = value,
            clock,
            static (_, _) => Task.FromResult("sent")) { Source = path };
        await model.PreviewAsync();
        await Assert.That(model.Results.Count).IsEqualTo(1);
        await Assert.That(retained).IsEmpty();
        model.Retain();
        await Assert.That(retained).IsEmpty();
        model.ApprovesRetention = true;
        model.Retain();
        await Assert.That(retained.Length).IsEqualTo(1);
        await model.PreviewAsync();
        model.ApprovesRetention = true;
        model.Retain();
        await Assert.That(retained.Length).IsEqualTo(1);
        model.Search = "cobalt";
        await Assert.That(model.Results.Count).IsEqualTo(1);
        model.Search = "missing search text";
        await Assert.That(model.Results).IsEmpty();
        model.Search = string.Empty;
        model.DeleteSelected();
        await Assert.That(retained.Length).IsEqualTo(1);
        model.ApprovesDeletion = true;
        model.DeleteSelected();
        await Assert.That(retained).IsEmpty();
        await Assert.That(File.Exists(path)).IsTrue();
    }

    /// <summary>Expiry removes persisted Master copies while source files remain untouched.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ExpiredCopiesAreRemovedOnLoad()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SessionFile);
        await WriteClaudeAsync(path, Guid.NewGuid());
        var record = (await SessionImporter.PreviewAsync(path, Origin(AgentKind.Claude), default))[0];
        var clock = new ManualTime();
        var expired = record with { RetainedUntil = clock.GetUtcNow().AddDays(-1) };
        ImportedSession[] saved = [expired];
        var model = new SessionLibraryViewModel(
            saved,
            static () => [],
            static () => Guid.Empty,
            value => saved = value,
            clock,
            static (_, _) => Task.FromResult("sent"));
        await Assert.That(model.Results).IsEmpty();
        await Assert.That(saved).IsEmpty();
        await Assert.That(File.Exists(path)).IsTrue();

        saved = [expired];
        var fails = true;
        var retry = new SessionLibraryViewModel(
            saved,
            static () => [],
            static () => Guid.Empty,
            value => saved = fails ? throw new IOException("Temporary failure") : value,
            clock,
            static (_, _) => Task.FromResult("sent"));
        await Assert.That(retry.Results).IsEmpty();
        await Assert.That(saved.Length).IsEqualTo(1);
        fails = false;
        retry.Search = "refresh";
        await Assert.That(saved).IsEmpty();
    }

    /// <summary>Importing and retaining never runs an agent. Resume requires an explicit prompt.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NativeResumeRequiresASeparateActionAndPreservesFailedDraft()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SessionFile);
        await WriteClaudeAsync(path, Guid.NewGuid());
        var calls = 0;
        var model = new SessionLibraryViewModel(
            [],
            static () => [Account()],
            static () => Guid.Empty,
            static _ => { },
            new ManualTime(),
            (_, _) =>
            {
                calls++;
                throw new InvalidOperationException("original account is offline");
            }) { Source = path };
        await model.PreviewAsync();
        await Assert.That(calls).IsEqualTo(0);
        await model.ResumeAsync();
        await Assert.That(calls).IsEqualTo(0);
        model.Prompt = "Continue the synthetic task.";
        await model.ResumeAsync();
        await Assert.That(calls).IsEqualTo(1);
        await Assert.That(model.Prompt).IsEqualTo("Continue the synthetic task.");
        await Assert.That(model.Status).Contains("offline");
    }

    /// <summary>Search and selection cannot transfer a draft to another provider session.</summary>
    /// <returns>The isolated draft and batch checks.</returns>
    [Test]
    internal async Task FilteredSessionDrafts()
    {
        using var folder = new TestFolder();
        const int batchSize = 2;
        const string alphaDraft = "Review alpha.";
        const string alpha = "alpha.jsonl";
        const string beta = "beta.jsonl";
        await WriteClaudeAsync(Path.Combine(folder.Path, alpha), Guid.NewGuid());
        await WriteClaudeAsync(Path.Combine(folder.Path, beta), Guid.NewGuid());
        var project = Guid.NewGuid();
        var calls = 0;
        ImportedSession[] saved = [];
        var model = new SessionLibraryViewModel(
            [],
            static () => [Account()],
            () => project,
            records => saved = records,
            new ManualTime(),
            (_, _) =>
            {
                calls++;
                return Task.FromResult("sent");
            }) { Source = folder.Path };
        await model.PreviewAsync();
        await Assert.That(model.Results.Count).IsEqualTo(batchSize);
        model.Search = alpha;
        model.Prompt = alphaDraft;
        model.ApprovesRetention = true;
        model.Search = beta;
        await Assert.That(model.Results.Count).IsEqualTo(1);
        await Assert.That(model.RetentionScope).Contains($"all {batchSize}");
        await Assert.That(model.ApprovesRetention).IsFalse();
        await Assert.That(model.Prompt).IsEmpty();
        await Assert.That(model.CanSend).IsFalse();
        await model.ResumeAsync();
        await Assert.That(calls).IsEqualTo(0);
        model.Prompt = "Review beta.";
        model.Search = alpha;
        await Assert.That(model.Prompt).IsEqualTo(alphaDraft);
        model.ApprovesRetention = true;
        model.RetentionDays++;
        model.Retain();
        await Assert.That(saved).IsEmpty();
        model.ApprovesRetention = true;
        model.Retain();
        await Assert.That(saved.Length).IsEqualTo(batchSize);
        await Assert.That(model.Prompt).IsEqualTo(alphaDraft);
        model.Search = beta;
        await Assert.That(model.Prompt).IsEqualTo("Review beta.");
    }

    /// <summary>Editing a source, account or project invalidates previous permission to retain.</summary>
    /// <returns>The stale consent checks.</returns>
    [Test]
    internal async Task PreviewConsentScope()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SessionFile);
        await WriteClaudeAsync(path, Guid.NewGuid());
        var project = Guid.NewGuid();
        ImportedSession[] saved = [];
        var model = new SessionLibraryViewModel(
            [],
            static () => [Account()],
            () => project,
            records => saved = records,
            new ManualTime(),
            static (_, _) => Task.FromResult("sent")) { Source = path };
        await model.PreviewAsync();
        model.ApprovesRetention = true;
        model.Source = folder.Path;
        await Assert.That(model.IsPreview).IsFalse();
        await Assert.That(model.ApprovesRetention).IsFalse();
        await model.PreviewAsync();
        model.ApprovesRetention = true;
        model.Account = Account();
        await Assert.That(model.IsPreview).IsFalse();
        await Assert.That(model.ApprovesRetention).IsFalse();
        await model.PreviewAsync();
        model.ApprovesRetention = true;
        project = Guid.NewGuid();
        model.Retain();
        await Assert.That(saved).IsEmpty();
        await Assert.That(model.ApprovesRetention).IsFalse();
        await Assert.That(model.Status).Contains("project changed");
    }

    /// <summary>Corrupt or mixed sessions fail the whole preview.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsMalformedAndMixedSessions()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SessionFile);
        await File.WriteAllTextAsync(path, "not JSON");
        await Assert.That(() => SessionImporter.PreviewAsync(path, Origin(AgentKind.Claude), default)).Throws<System.Text.Json.JsonException>();
        await WriteClaudeAsync(path, Guid.NewGuid());
        var second = """{"type":"user","sessionId":"@next","message":{"role":"user","content":"another session"}}""".Replace("@next", Guid.NewGuid().ToString(), StringComparison.Ordinal);
        await File.AppendAllTextAsync(path, $"\n{second}");
        await Assert.That(() => SessionImporter.PreviewAsync(path, Origin(AgentKind.Claude), default)).Throws<System.Text.Json.JsonException>();
    }

    /// <summary>Unsupported files and excessive file counts fail before storing any preview.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsUnsupportedAndExcessiveSources()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, "credentials.json");
        await File.WriteAllTextAsync(path, "{}");
        await Assert.That(() => SessionImporter.PreviewAsync(path, Origin(AgentKind.Codex), default)).Throws<IOException>();
        const int excessiveFiles = 201;
        for (var index = 0; index < excessiveFiles; index++)
        {
            await File.WriteAllTextAsync(Path.Combine(folder.Path, $"{index}.jsonl"), string.Empty);
        }

        await Assert.That(() => SessionImporter.PreviewAsync(folder.Path, Origin(AgentKind.Codex), default)).Throws<IOException>();
    }

    /// <summary>Worktree paths are data and never become commands or native session identifiers.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task WorktreesRemainReadOnlyImports()
    {
        using var folder = new TestFolder();
        var imported = WorktreeImports.Parse($"worktree {folder.Path}\0HEAD fake\0branch refs/heads/main\0\0", Origin(AgentKind.Claude));
        await Assert.That(imported.Length).IsEqualTo(1);
        await Assert.That(imported[0].HasNativeSession).IsFalse();
        await Assert.That(imported[0].Folder).IsEqualTo(folder.Path);
        await Assert.That(imported[0].Access).Contains("Read-only");
    }

    /// <summary>Cancelled imports and unsupported provider histories are rejected before retention.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CancellationAndUnsupportedProvidersDoNotImport()
    {
        using var folder = new TestFolder();
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        await Assert.That(() => SessionImporter.PreviewAsync(folder.Path, Origin(AgentKind.Claude), stop.Token)).Throws<OperationCanceledException>();
        var path = Path.Combine(folder.Path, SessionFile);
        await WriteClaudeAsync(path, Guid.NewGuid());
        await Assert.That(() => SessionImporter.PreviewAsync(path, Origin(AgentKind.Pi), default)).Throws<IOException>();
    }

    /// <summary>A failed Master save keeps the reviewed preview and reports recovery.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task FailedRetentionPreservesPreview()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, SessionFile);
        await WriteClaudeAsync(path, Guid.NewGuid());
        var model = new SessionLibraryViewModel(
            [],
            static () => [Account()],
            static () => Guid.Empty,
            static _ => throw new IOException("synthetic storage failure"),
            new ManualTime(),
            static (_, _) => Task.FromResult("sent")) { Source = path };
        await model.PreviewAsync();
        model.ApprovesRetention = true;
        model.Retain();
        await Assert.That(model.Results.Count).IsEqualTo(1);
        await Assert.That(model.Status).Contains("could not be saved");
        await Assert.That(model.Selected!.RetainedUntil).IsEqualTo(default(DateTimeOffset));
    }

    /// <summary>Builds synthetic account provenance without reading configuration.</summary>
    /// <param name="kind">The format.</param>
    /// <returns>The origin.</returns>
    private static SessionImportOrigin Origin(AgentKind kind) => new(kind, Guid.NewGuid(), "synthetic", "Synthetic account", Guid.NewGuid());

    /// <summary>Builds the configured account used by isolated view model tests.</summary>
    /// <returns>The account.</returns>
    private static NodeViewModel Account() => new(Guid.NewGuid(), new("synthetic", AgentKind.Claude, "Synthetic", string.Empty, string.Empty, [], default), null, static () => { });

    /// <summary>Writes a visible synthetic conversation.</summary>
    /// <param name="path">The fixture file.</param>
    /// <param name="session">The session.</param>
    /// <returns>The write.</returns>
    private static Task WriteClaudeAsync(string path, Guid session)
    {
        const string source = """{"type":"user","sessionId":"@session","cwd":"workspace","message":{"role":"user","content":"@fact"}}""";
        return File.WriteAllTextAsync(path, source.Replace(SessionMarker, session.ToString(), StringComparison.Ordinal).Replace(FactMarker, Fact, StringComparison.Ordinal));
    }
}
