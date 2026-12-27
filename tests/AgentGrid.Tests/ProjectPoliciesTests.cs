// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Projects;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Verifies owner policy precedence, persistence and fail closed route checks.</summary>
internal sealed class ProjectPoliciesTests
{
    /// <summary>The number of independent projects in the replacement test.</summary>
    private const int TwoProjects = 2;

    /// <summary>The command keyword.</summary>
    private const string PolicyCommand = "policy";

    /// <summary>The provider tool denied by the examples.</summary>
    private const string Bash = "Bash";

    /// <summary>The resource kind used in network examples.</summary>
    private const string Network = "network";

    /// <summary>The universal resource target.</summary>
    private const string AllTargets = "*";

    /// <summary>The filesystem resource kind.</summary>
    private const string PathKind = "path";

    /// <summary>Every ordering produces the same conservative decision.</summary>
    /// <param name="kind">The resource kind.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(ProjectPolicyRule.Tool)]
    [Arguments(PathKind)]
    [Arguments(Network)]
    internal async Task DenyOverridesAskAndAllow(string kind)
    {
        using var folder = new TestFolder();
        var policy = Create(folder.Path) with
        {
            Rules = [new(kind, AllTargets, ProjectPolicyRule.Allow), new(kind, AllTargets, ProjectPolicyRule.Ask), new(kind, AllTargets, ProjectPolicyRule.Deny)],
        };
        await Assert.That(policy.Evaluate(kind, folder.Path)).IsEqualTo(ProjectPolicyRule.Deny);
        var reversed = (ProjectPolicyRule[])policy.Rules.Clone();
        Array.Reverse(reversed);
        await Assert.That((policy with { Rules = reversed }).Evaluate(kind, folder.Path)).IsEqualTo(ProjectPolicyRule.Deny);
        var asking = policy with { Rules = [new(kind, AllTargets, ProjectPolicyRule.Allow), new(kind, AllTargets, ProjectPolicyRule.Ask)] };
        await Assert.That(asking.Evaluate(kind, folder.Path)).IsEqualTo(ProjectPolicyRule.Ask);
    }

    /// <summary>Literal matches precede the default and unmatched targets use it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PreviewUsesDefaultAndLiteralTargets()
    {
        using var folder = new TestFolder();
        var policy = Create(folder.Path) with { Default = ProjectPolicyRule.Deny, Rules = [new(ProjectPolicyRule.Tool, "read", ProjectPolicyRule.Allow)] };
        await Assert.That(policy.Evaluate(ProjectPolicyRule.Tool, "read")).IsEqualTo(ProjectPolicyRule.Allow);
        await Assert.That(policy.Evaluate(ProjectPolicyRule.Tool, "Read")).IsEqualTo(ProjectPolicyRule.Deny);
        await Assert.That(policy.Evaluate(Network, "example.com")).IsEqualTo(ProjectPolicyRule.Deny);
    }

    /// <summary>The owner store replaces only the selected project.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SavesAndReplacesOwnerPolicies()
    {
        using var folder = new TestFolder();
        var store = new ProjectPolicies(folder.Path);
        var first = Create(folder.Path);
        store.Set(first);
        store.Set(Create(folder.Path));
        store.Set(first with { Default = ProjectPolicyRule.Deny });
        var policies = store.Read();
        await Assert.That(policies.Length).IsEqualTo(TwoProjects);
        await Assert.That(policies[^1].Default).IsEqualTo(ProjectPolicyRule.Deny);
    }

    /// <summary>Unrestricted requests retain existing behavior.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AllowsPoliciesWithoutRestrictions()
    {
        using var folder = new TestFolder();
        var store = new ProjectPolicies(folder.Path);
        store.RequireSupported(Guid.Empty, folder.Path);
        store.Set(Create(folder.Path) with { Rules = [new(ProjectPolicyRule.Tool, "read", ProjectPolicyRule.Allow)] });
        store.RequireSupported(Guid.Empty, folder.Path);
        await Assert.That(store.Read().Length).IsEqualTo(1);
    }

    /// <summary>Required policies block local, copied, delegated, cloud and failover requests.</summary>
    /// <param name="decision">The required decision.</param>
    /// <param name="epoch">The failover generation.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(ProjectPolicyRule.Ask, 0)]
    [Arguments(ProjectPolicyRule.Deny, 0)]
    [Arguments(ProjectPolicyRule.Ask, 1)]
    [Arguments(ProjectPolicyRule.Deny, 1)]
    [Arguments(ProjectPolicyRule.Deny, 2)]
    internal async Task RequiredPolicyBlocksEveryRoute(string decision, int epoch)
    {
        using var folder = new TestFolder();
        var store = new ProjectPolicies(folder.Path);
        var policy = Create(folder.Path) with { Rules = [new(Network, AllTargets, decision)] };
        store.Set(policy);
        var request = Request(policy.ProjectId, "relocated-copy", epoch);
        await Assert.That(() => store.RequireSupported(request)).Throws<InvalidOperationException>();
        await Assert.That(() => store.RequireSupported(request with { ProjectId = Guid.Empty })).Throws<InvalidOperationException>();
        await Assert.That(() => store.RequireSupported(policy.ProjectId, folder.Path)).Throws<InvalidOperationException>();
    }

    /// <summary>Invalid enum strings, relative paths and empty project identifiers are rejected.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InvalidPolicyCannotReplaceValidPolicy()
    {
        using var folder = new TestFolder();
        var store = new ProjectPolicies(folder.Path);
        var policy = Create(folder.Path);
        store.Set(policy);
        await Assert.That(() => store.Set(policy with { Default = "ignore" })).Throws<InvalidDataException>();
        await Assert.That(() => store.Set(policy with { ProjectId = Guid.Empty })).Throws<InvalidDataException>();
        await Assert.That(() => store.Set(policy with { Folder = "relative" })).Throws<InvalidDataException>();
        await Assert.That(() => store.Set(policy with { Rules = [new("shell", AllTargets, ProjectPolicyRule.Allow)] })).Throws<InvalidDataException>();
        await Assert.That(() => store.Set(policy with { Rules = [new(PathKind, "relative", ProjectPolicyRule.Deny)] })).Throws<InvalidDataException>();
        await Assert.That(store.Read()[0].Default).IsEqualTo(ProjectPolicyRule.Allow);
    }

    /// <summary>Malformed persisted policy never becomes unrestricted.</summary>
    /// <param name="content">The invalid persisted content.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("null")]
    [Arguments("{")]
    [Arguments("[{\"Default\":\"deny\"}]")]
    internal async Task InvalidStoreFailsClosed(string content)
    {
        using var folder = new TestFolder();
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "project-policies.json"), content);
        await Assert.That(() => new ProjectPolicies(folder.Path).RequireSupported(Guid.Empty, folder.Path)).Throws<InvalidDataException>();
    }

    /// <summary>Claude receives exact denies while incompatible and cloud drivers are refused.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ClaudeExactDenyIsEnforceable()
    {
        using var folder = new TestFolder();
        var projectFolder = Canonical(folder.Path);
        var store = new ProjectPolicies(folder.Path);
        var policy = Create(projectFolder) with { Rules = [new(ProjectPolicyRule.Tool, Bash, ProjectPolicyRule.Deny)] };
        store.Set(policy);
        var request = Request(policy.ProjectId, projectFolder);
        store.RequireSupported(request, AgentKind.Claude);
        await Assert.That(store.ClaudeDeniedTools(request)[0]).IsEqualTo(Bash);
        var arguments = ClaudeDriver.CreateArguments(request, store.ClaudeDeniedTools(request));
        await Assert.That(arguments[arguments.IndexOf("--disallowedTools") + 1]).IsEqualTo(Bash);
        await Assert.That(arguments[arguments.IndexOf("--permission-mode") + 1]).IsEqualTo("bypassPermissions");
        await Assert.That(() => store.RequireSupported(request, AgentKind.Codex)).Throws<InvalidOperationException>();
        await Assert.That(() => store.RequireSupported(request, AgentKind.Claude, isCloud: true)).Throws<InvalidOperationException>();
        await Assert.That(() => store.RequireSupported(policy.ProjectId, projectFolder)).Throws<InvalidOperationException>();
        store.Set(policy with { Rules = [new(ProjectPolicyRule.Tool, AllTargets, ProjectPolicyRule.Deny)] });
        await Assert.That(() => store.RequireSupported(request, AgentKind.Claude)).Throws<InvalidOperationException>();
    }

    /// <summary>Unverified provider controls never turn into weaker restrictions.</summary>
    /// <param name="kind">The resource kind.</param>
    /// <param name="target">The rule target.</param>
    /// <param name="decision">The required decision.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(ProjectPolicyRule.Tool, Bash, ProjectPolicyRule.Ask)]
    [Arguments(ProjectPolicyRule.Tool, "EndConversation", ProjectPolicyRule.Deny)]
    [Arguments(Network, AllTargets, ProjectPolicyRule.Deny)]
    [Arguments(PathKind, AllTargets, ProjectPolicyRule.Deny)]
    internal async Task UnsupportedClaudePoliciesFailClosed(string kind, string target, string decision)
    {
        using var folder = new TestFolder();
        var store = new ProjectPolicies(folder.Path);
        var policy = Create(folder.Path) with { Rules = [new(kind, target, decision)] };
        store.Set(policy);
        await Assert.That(() => store.RequireSupported(policy.ProjectId, folder.Path, AgentKind.Claude)).Throws<InvalidOperationException>();
    }

    /// <summary>The local command imports policies and explains effective decisions and controls.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OwnerCommandImportsAndPreviews()
    {
        using var folder = new TestFolder();
        var store = new ProjectPolicies(folder.Path);
        var policy = Create(folder.Path) with { Rules = [new(ProjectPolicyRule.Tool, Bash, ProjectPolicyRule.Deny)] };
        var file = Path.Combine(folder.Path, "import.json");
        await File.WriteAllTextAsync(file, System.Text.Json.JsonSerializer.Serialize(policy, ProjectPolicyJson.Default.ProjectPolicy));
        await using var output = new StringWriter();
        await Assert.That(await ProjectPolicyCommand.RunAsync([PolicyCommand, "set", file], output, store)).IsEqualTo(0);
        await Assert.That(await ProjectPolicyCommand.RunAsync([PolicyCommand, "preview", policy.ProjectId.ToString(), ProjectPolicyRule.Tool, Bash], output, store)).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains("Effective decision deny");
        await Assert.That(output.ToString()).Contains("Local Claude exact tool deny control supported");
        await Assert.That(await ProjectPolicyCommand.RunAsync([PolicyCommand], output, store)).IsEqualTo(TwoProjects);
    }

    /// <summary>Owner edits after admission cannot remove controls from the process being launched.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AdmittedDenialsRemainPinned()
    {
        using var folder = new TestFolder();
        var store = new ProjectPolicies(folder.Path);
        var policy = Create(folder.Path) with { Rules = [new(ProjectPolicyRule.Tool, Bash, ProjectPolicyRule.Deny)] };
        store.Set(policy);
        var request = Request(policy.ProjectId, policy.Folder);
        var admitted = store.Authorize(request, AgentKind.Claude);
        store.Set(policy with { Rules = [] });
        var arguments = ClaudeDriver.CreateArguments(request, admitted);
        await Assert.That(arguments[arguments.IndexOf("--disallowedTools") + 1]).IsEqualTo(Bash);
        await Assert.That(store.ClaudeDeniedTools(request).Length).IsEqualTo(0);
    }

    /// <summary>Canonical boundaries cannot be bypassed by changing project identity.</summary>
    /// <param name="variation">The alternative path form.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("trailing")]
    [Arguments("dots")]
    [Arguments("nested")]
    internal async Task AlternatePathsKeepRestrictions(string variation)
    {
        using var folder = new TestFolder();
        var projectFolder = Canonical(folder.Path);
        var child = Directory.CreateDirectory(Path.Combine(projectFolder, "child")).FullName;
        var store = new ProjectPolicies(folder.Path);
        var policy = Create(projectFolder) with { Rules = [new(ProjectPolicyRule.Tool, Bash, ProjectPolicyRule.Deny)] };
        store.Set(policy);
        var target = variation switch
        {
            "trailing" => $"{projectFolder}{Path.DirectorySeparatorChar}",
            "dots" => Path.Combine(child, ".."),
            _ => child,
        };
        var request = Request(Guid.NewGuid(), target);
        if (variation == "dots")
        {
            await Assert.That(() => store.ClaudeDeniedTools(request)).Throws<InvalidOperationException>();
        }
        else
        {
            await Assert.That(store.ClaudeDeniedTools(request)[0]).IsEqualTo(Bash);
        }

        await Assert.That(() => store.RequireSupported(request, AgentKind.Codex)).Throws<InvalidOperationException>();
    }

    /// <summary>Reparse points cannot redirect a differently identified project around owner policy.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LinkedDirectoriesFailClosed()
    {
        using var folder = new TestFolder();
        using var aliases = new TestFolder();
        var link = Path.Combine(Canonical(aliases.Path), "link");
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            string[] arguments = ["/d", "/c", "mklink", "/J", link, folder.Path];
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            var result = await ToolProcess.RunAsync(start, CancellationToken.None);
            await Assert.That(result.Code).IsEqualTo(0);
        }
        else
        {
            _ = Directory.CreateSymbolicLink(link, folder.Path);
        }

        var store = new ProjectPolicies(folder.Path);
        store.Set(Create(folder.Path) with { Rules = [new(ProjectPolicyRule.Tool, Bash, ProjectPolicyRule.Deny)] });
        await Assert.That(() => store.RequireSupported(Request(Guid.NewGuid(), link), AgentKind.Claude)).Throws<InvalidOperationException>();
    }

    /// <summary>Creates a run without depending on owner installation state.</summary>
    /// <param name="projectId">The requested identity.</param>
    /// <param name="folder">The working directory.</param>
    /// <param name="epoch">The failover generation.</param>
    /// <returns>The run.</returns>
    private static RunRequest Request(Guid projectId, string folder, int epoch = 0) => new(
        Guid.NewGuid(),
        "provider",
        "agent",
        string.Empty,
        string.Empty,
        PermissionLevel.Full,
        folder,
        string.Empty,
        "task",
        string.Empty,
        Guid.NewGuid(),
        epoch) { ProjectId = projectId };

    /// <summary>Uses physical temp directories on systems where the standard temp root is linked.</summary>
    /// <param name="path">The owned temporary path.</param>
    /// <returns>The physical directory.</returns>
    private static string Canonical(string path)
    {
        var directory = new DirectoryInfo(path);
        if (directory.Parent is not { } parent)
        {
            return directory.FullName;
        }

        return directory.ResolveLinkTarget(returnFinalTarget: true) is { } target
            ? target.FullName
            : Path.Combine(Canonical(parent.FullName), directory.Name);
    }

    /// <summary>Creates an unrestricted owner policy.</summary>
    /// <param name="folder">The original project folder.</param>
    /// <returns>The policy.</returns>
    private static ProjectPolicy Create(string folder) => new() { ProjectId = Guid.NewGuid(), Folder = Canonical(folder) };
}
