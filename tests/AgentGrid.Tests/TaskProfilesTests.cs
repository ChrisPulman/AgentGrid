// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises persisted project defaults and external credential references.</summary>
internal sealed class TaskProfilesTests
{
    /// <summary>List operation.</summary>
    private const string ListAction = "list";

    /// <summary>Save operation.</summary>
    private const string SetAction = "set";

    /// <summary>Inspect operation.</summary>
    private const string ShowAction = "show";

    /// <summary>Select operation.</summary>
    private const string SelectAction = "select";

    /// <summary>Delete operation.</summary>
    private const string RemoveAction = "remove";

    /// <summary>Absent profile name.</summary>
    private const string Missing = "missing";

    /// <summary>Project command.</summary>
    private const string Project = "project";

    /// <summary>Environment command.</summary>
    private const string EnvironmentKind = "environment";

    /// <summary>Identity option.</summary>
    private const string NameOption = "--name";

    /// <summary>Project name.</summary>
    private const string Work = "work";

    /// <summary>Environment name.</summary>
    private const string Office = "office";

    /// <summary>Credential file option.</summary>
    private const string ConfigOption = "--config";

    /// <summary>Named environment option.</summary>
    private const string EnvironmentOption = "--environment";

    /// <summary>Directory option.</summary>
    private const string DirectoryOption = "--directory";

    /// <summary>Installation option.</summary>
    private const string InstallationOption = "--installation";

    /// <summary>Installed agent.</summary>
    private const string Codex = "codex";

    /// <summary>Host directory.</summary>
    private const string Repository = "/remote/repository";

    /// <summary>Example model.</summary>
    private const string Model = "example-model";

    /// <summary>Profiles persist without copying secrets and explicit targets bypass selected projects.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task DefaultsAndCredentials()
    {
        using var home = new TestFolder();
        var config = Path.Combine(home.Path, "owner.json");
        const string secret = "credential-content-must-stay-separate";
        await File.WriteAllTextAsync(config, secret);
        await using var output = new StringWriter();
        await TaskProfiles.RunAsync([EnvironmentKind, SetAction, NameOption, Office, ConfigOption, config], output, home.Path);
        await TaskProfiles.RunAsync([Project, SetAction, NameOption, Work, DirectoryOption, Repository, InstallationOption, Codex, "--model", Model, EnvironmentOption, Office], output, home.Path);
        await TaskProfiles.RunAsync([Project, SelectAction, NameOption, Work], output, home.Path);
        await TaskProfiles.RunAsync([EnvironmentKind, SelectAction, NameOption, Office], output, home.Path);
        var plain = new TaskOptions(TaskOptions.Submit, Guid.NewGuid(), string.Empty, string.Empty, PermissionLevel.ReadOnly);
        var resolved = TaskProfiles.Apply(plain, home.Path);
        await Assert.That(resolved.Directory).IsEqualTo(Repository);
        await Assert.That(resolved.Installation).IsEqualTo(Codex);
        await Assert.That(resolved.Model).IsEqualTo(Model);
        await Assert.That(resolved.Environment).IsEqualTo(Office);
        await Assert.That(TaskProfiles.EndpointPath(resolved.Environment, home.Path)).IsEqualTo(config);
        await Assert.That(TaskProfiles.EndpointPath(null, home.Path)).IsEqualTo(config);
        var explicitTarget = plain with { Directory = "C:/other", Installation = "other" };
        await Assert.That(TaskProfiles.Apply(explicitTarget, home.Path)).IsEqualTo(explicitTarget);
        var overrideModel = TaskProfiles.Apply(plain with { Project = Work, Model = "override" }, home.Path);
        await Assert.That(overrideModel.Model).IsEqualTo("override");
        var journal = await File.ReadAllTextAsync(Path.Combine(home.Path, "profiles.json"));
        await Assert.That(journal).DoesNotContain(secret);
        await Assert.That(output.ToString()).DoesNotContain(secret);
        await Assert.That(await File.ReadAllTextAsync(config)).IsEqualTo(secret);
    }

    /// <summary>Edits are idempotent and dependent environment deletion is refused.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task UpdateAndRemoval()
    {
        using var home = new TestFolder();
        var config = Path.Combine(home.Path, "owner.json");
        await File.WriteAllTextAsync(config, "{}");
        await using var output = new StringWriter();
        await TaskProfiles.RunAsync([EnvironmentKind, SetAction, NameOption, Office, ConfigOption, config], output, home.Path);
        string[] project = [Project, SetAction, NameOption, Work, DirectoryOption, Repository, InstallationOption, Codex, EnvironmentOption, Office];
        await TaskProfiles.RunAsync(project, output, home.Path);
        await TaskProfiles.RunAsync(project, output, home.Path);
        _ = output.GetStringBuilder().Clear();
        await TaskProfiles.RunAsync([Project, ListAction], output, home.Path);
        using var list = JsonDocument.Parse(output.ToString());
        await Assert.That(list.RootElement.GetProperty("projects").GetArrayLength()).IsEqualTo(1);
        await Assert.That(async () => await TaskProfiles.RunAsync([EnvironmentKind, RemoveAction, NameOption, Office], output, home.Path)).Throws<ArgumentException>();
        await TaskProfiles.RunAsync([Project, SelectAction, NameOption, Work], output, home.Path);
        await TaskProfiles.RunAsync([Project, RemoveAction, NameOption, Work], output, home.Path);
        await TaskProfiles.RunAsync([EnvironmentKind, SelectAction, NameOption, Office], output, home.Path);
        await TaskProfiles.RunAsync([EnvironmentKind, RemoveAction, NameOption, Office], output, home.Path);
        var saved = new TaskProfilesStore(home.Path).Load();
        await Assert.That(saved.Projects).IsEmpty();
        await Assert.That(saved.Environments).IsEmpty();
        await Assert.That(saved.Project).IsEmpty();
        await Assert.That(saved.Environment).IsEmpty();
        await Assert.That(File.Exists(config)).IsTrue();
    }

    /// <summary>Invalid mutations leave the journal unchanged and missing targets fail closed.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task InvalidOptionsAndMissingTargets()
    {
        using var home = new TestFolder();
        await using var output = new StringWriter();
        await TaskProfiles.RunAsync([Project, SetAction, NameOption, Work, DirectoryOption, Repository, InstallationOption, Codex], output, home.Path);
        var path = Path.Combine(home.Path, "profiles.json");
        var before = await File.ReadAllTextAsync(path);
        string[][] commands =
        [
            [Project, SetAction, NameOption, "../escape", DirectoryOption, Repository, InstallationOption, Codex],
            [Project, SetAction, NameOption, Work, DirectoryOption, Repository, InstallationOption, Codex, EnvironmentOption, Missing],
            [EnvironmentKind, SetAction, NameOption, Office, ConfigOption, "relative.json"],
            [Project, ShowAction, NameOption, Missing],
            [Project, ListAction, NameOption, Work],
            [Project, SetAction, NameOption, Work, NameOption, Work],
        ];
        foreach (var command in commands)
        {
            await Assert.That(async () => await TaskProfiles.RunAsync(command, output, home.Path)).Throws<ArgumentException>();
        }

        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(before);
        await Assert.That(() => TaskProfiles.EndpointPath(Missing, home.Path)).Throws<ArgumentException>();
        var options = new TaskOptions(TaskOptions.Submit, Guid.NewGuid(), string.Empty, string.Empty, PermissionLevel.ReadOnly) { Project = Missing };
        await Assert.That(() => TaskProfiles.Apply(options, home.Path)).Throws<ArgumentException>();
        await File.WriteAllTextAsync(path, "{broken");
        await Assert.That(() => new TaskProfilesStore(home.Path).Load()).Throws<IOException>();
    }
}
