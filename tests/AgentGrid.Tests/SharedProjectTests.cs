// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks how hosts work together on a project, with the skills and files they need.</summary>
internal sealed class SharedProjectTests
{
    /// <summary>The host that has the project.</summary>
    private const string North = "North";

    /// <summary>The host that does not have it.</summary>
    private const string South = "South";

    /// <summary>The skill that only one host has.</summary>
    private const string Skill = "painting";

    /// <summary>The file the user is about to commit.</summary>
    private const string StagedFile = "staged.txt";

    /// <summary>A plan with sub-tasks on both hosts, and one that needs the changes of the others.</summary>
    private const string SharedPlan = FakeDriver.PlanMark
        + """{"tasks":[{"id":"a","node":"me","prompt":"WRITE a.txt alpha"},{"id":"b","node":"n1","prompt":"WRITE b.txt beta"},"""
        + """{"id":"c","node":"n1","after":["a","b"],"prompt":"READ a.txt"}]}""";

    /// <summary>The lane of the second sub-task.</summary>
    private const int SecondLane = 2;

    /// <summary>The seconds an orchestrator waits for a busy node.</summary>
    private const int Patience = 2;

    /// <summary>What the first sub-task says.</summary>
    private const string FirstWord = "alpha";

    /// <summary>Allows one agent.</summary>
    private static readonly NodeLimits _oneAgent = new(1, 100, 0, 1, PermissionLevel.AutoEdit);

    /// <summary>The host that leads.</summary>
    private static readonly int[] _first = [0];

    /// <summary>The host that helps.</summary>
    private static readonly int[] _second = [1];

    /// <summary>A folder is found in its repository, also through a link to the repository.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task FolderIsFoundThroughALink()
    {
        using var repository = await TestRepository.CreateAsync();
        _ = Directory.CreateDirectory(Path.Combine(repository.Root, "src", "app"));
        await Assert.That(await Repository.FindInnerAsync(repository.Root, CancellationToken.None)).IsEmpty();
        await Assert.That(await Repository.FindInnerAsync(Path.Combine(repository.Root, "src", "app"), CancellationToken.None)).IsEqualTo("src/app");

        // Windows only lets administrators create links.
        Skip.When(OperatingSystem.IsWindows(), "Links need the rights of an administrator on Windows.");
        var link = $"{repository.Remote}.link";
        _ = Directory.CreateSymbolicLink(link, repository.Root);
        await Assert.That(await Repository.FindInnerAsync(Path.Combine(link, "src", "app"), CancellationToken.None)).IsEqualTo("src/app");
    }

    /// <summary>Two hosts change a project that only one has. The user's own work stays as it is.</summary>
    /// <param name="extraStep">Whether another lane precedes the dependent reader.</param>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task ChangesOfAllHostsAreMerged(bool extraStep)
    {
        using var repository = await TestRepository.CreateAsync();
        repository.Write(StagedFile, "staged\n");
        _ = await repository.GitAsync("add", StagedFile);
        var head = await repository.GitAsync("rev-parse", "HEAD");
        await using var grid = await TestGrid.StartAsync(North, South);
        var observer = grid.Masters[0].Observer;
        var plan = extraStep
            ? SharedPlan.Replace("""{"id":"a",""", """{"id":"check","node":"me","prompt":"Check project."},{"id":"a",""", StringComparison.Ordinal)
            : SharedPlan;
        var task = Start(grid, repository, plan);
        await grid.Masters[0].ReachAsync(task, RunPhase.Completed);
        await Assert.That(repository.Read("a.txt")).IsEqualTo("alpha\n");
        await Assert.That(repository.Read("b.txt")).IsEqualTo("beta\n");
        await Assert.That(observer.GetText(task)).Contains("Merged into the project: b.txt.").And.Contains("No files of the project changed.");

        // Each retry gets its own lane, so only the plan assignment identifies the dependent reader.
        var readers = new List<int>();
        for (var lane = 1; observer.GetLane(task, lane) is { } info; lane++)
        {
            if (info.AssignmentId == "c" && observer.GetPhase(task, lane) == RunPhase.Completed)
            {
                readers.Add(lane);
            }
        }

        await Assert.That(readers).HasSingleItem();
        await Assert.That(observer.GetLane(task, readers[0])!.Prompt).IsEqualTo("READ a.txt");
        await Assert.That(observer.GetText(task, readers[0])).StartsWith(FirstWord);
        await Assert.That(await repository.GitAsync("rev-parse", "HEAD")).IsEqualTo(head);
        await Assert.That(await repository.GitAsync("diff", "--cached", "--name-only")).IsEqualTo(StagedFile);
        await Assert.That(await repository.GitAsync("for-each-ref", "refs/agentgrid")).IsEmpty();
        await Wait.UntilAsync(() => CountCopies(grid.Nodes[0]) + CountCopies(grid.Nodes[1]) == 0);
    }

    /// <summary>Tracks both the local and remote workers back to the parent task through project exchange.</summary>
    /// <returns>The end-to-end attribution check.</returns>
    [Test]
    internal async Task ReturnedChangesIdentifyActualHosts()
    {
        using var repository = await TestRepository.CreateAsync();
        await using var grid = await TestGrid.StartAsync(North, South);
        var root = repository.Root;
        await OriginStore.SetEnabledAsync(root, true, CancellationToken.None);
        try
        {
            var task = Start(grid, repository, SharedPlan);
            await grid.Masters[0].ReachAsync(task, RunPhase.Completed);
            string[] paths = ["a.txt", "b.txt"];
            var rows = await OriginReview.ReadAsync(root, paths, CancellationToken.None);
            await Assert.That(rows.Length).IsEqualTo(paths.Length);
            for (var index = 0; index < paths.Length; index++)
            {
                var row = rows[index];
                await Assert.That(row.Path).IsEqualTo(paths[index]);
                await Assert.That(row.Kind).IsEqualTo("Worker").Because(row.Evidence);

                // A preferred worker can still be connecting. Attribute each file to the driver that actually wrote it.
                var command = $"{FakeDriver.WriteMark}{row.Path} ";
                var writers = grid.Nodes.FindAll(node => Array.Exists(node.Driver.Requests.ToArray(), request => request.Prompt.StartsWith(command, StringComparison.Ordinal)));
                await Assert.That(writers).HasSingleItem();
                await Assert.That(row.Actor).Contains(writers[0].Settings.Id.ToString("N"));
                await Assert.That(row.Task).IsEqualTo(task.ToString("D"));
            }
        }
        finally
        {
            await OriginStore.SetEnabledAsync(root, false, CancellationToken.None);
        }
    }

    /// <summary>When two nodes change the same line, both versions are in the file and the orchestrator knows it.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task ConflictsAreMarked()
    {
        const string Plan = FakeDriver.PlanMark + """{"tasks":[{"id":"a","node":"me","prompt":"WRITE same.txt alpha"},{"id":"b","node":"n1","prompt":"WRITE same.txt beta"}]}""";
        using var repository = await TestRepository.CreateAsync();
        await using var grid = await TestGrid.StartAsync(North, South);

        // Keep the first writer on North and leave no local slot for the second while South connects.
        grid.Masters[0].Link.SetLimits(_oneAgent);
        await Wait.UntilAsync(() => grid.Masters[0].Limits == _oneAgent);
        foreach (var node in grid.Nodes)
        {
            // A busy host starts its sub-task later. Both have to start from the same state, or there is nothing to disagree about.
            node.Driver.BeforeWrite = () => Wait.UntilAsync(() => grid.Nodes.TrueForAll(static other => other.Driver.WasAskedToWrite));
        }

        var task = Start(grid, repository, Plan);
        await grid.Masters[0].ReachAsync(task, RunPhase.Completed);
        foreach (var node in grid.Nodes)
        {
            var writes = Array.FindAll(node.Driver.Requests.ToArray(), static request => request.Prompt.StartsWith(FakeDriver.WriteMark, StringComparison.Ordinal));
            await Assert.That(writes).HasSingleItem();
        }

        await Assert.That(grid.Masters[0].Observer.GetText(task)).Contains("CONFLICTS, marked in the files: same.txt.");
        await Assert.That(repository.Read("same.txt")).Contains("<<<<<<<").And.Contains(FirstWord).And.Contains("beta");
    }

    /// <summary>An orchestrator whose host does not have the project does not start.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task OrchestratorNeedsTheProject()
    {
        using var repository = await TestRepository.CreateAsync();
        await using var grid = await TestGrid.StartAsync(South);
        var project = new ProjectInfo(Guid.NewGuid(), "Sample", string.Empty, []);
        var request = grid.Create("hello", _first, []) with { Project = project };
        _ = grid.Masters[0].Link.StartTask(request);
        await grid.Masters[0].ReachAsync(request.TaskId, RunPhase.Failed);
        await Assert.That(grid.Masters[0].Observer.GetMessage(request.TaskId)).Contains("Sample is not on South");
    }

    /// <summary>A sub-task goes to the node that has the skill, and a skill that no node has is skipped.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task SkillDecidesWhoWorks()
    {
        const string Plan = FakeDriver.PlanMark + """{"tasks":[{"id":"a","tools":["painting","juggling"],"prompt":"alpha"},{"id":"b","tools":["Painting"],"prompt":"beta"}]}""";
        await using var grid = await TestGrid.StartAsync([new(Skill, "Paints a picture")], North, "West", South);
        grid.Masters[^1].Link.SetLimits(_oneAgent);
        await Wait.UntilAsync(() => grid.Masters[^1].Limits == _oneAgent);
        var request = grid.Create(Plan, _first, [1, SecondLane]) with { Tools = [Skill, "juggling"] };
        _ = grid.Masters[0].Link.StartTask(request);
        await grid.Masters[0].ReachAsync(request.TaskId, RunPhase.Completed);
        var observer = grid.Masters[0].Observer;
        await Assert.That(observer.GetLane(request.TaskId, 1)!.Host).IsEqualTo(South);
        await Assert.That(observer.GetLane(request.TaskId, SecondLane)!.Host).IsEqualTo(South);
        await Assert.That(observer.GetText(request.TaskId, 1)).Contains("[Skipped]").And.Contains("Use painting (a skill)").And.DoesNotContain("Use juggling");
        var brief = grid.Nodes[0].Driver.Requests.ToArray()[0].Prompt;
        await Assert.That(brief).Contains("- painting: n2").And.Contains("Skills: painting").And.DoesNotContain("- juggling");
    }

    /// <summary>Work does not wait forever for the only node that has the skill.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task BusySkillIsSkippedInTheEnd()
    {
        const string Plan = FakeDriver.PlanMark + """{"tasks":[{"id":"a","tools":["painting"],"prompt":"alpha"}]}""";
        await using var grid = await TestGrid.StartAsync([new(Skill, "Paints a picture")], North, "West", South);
        var painter = grid.Masters[^1];
        grid.Nodes[0].Store.SaveSettings(grid.Nodes[0].Settings with { Limits = _oneAgent, Orchestrator = new() { QueuedSeconds = Patience } });
        painter.Link.SetLimits(_oneAgent);
        await Wait.UntilAsync(() => grid.Masters[0].Limits == _oneAgent && painter.Limits == _oneAgent);
        await painter.ReachAsync(painter.Start(FakeDriver.WaitPrompt), RunPhase.Running);
        var task = grid.Start(Plan, _first, [1, SecondLane]);
        await grid.Masters[0].ReachAsync(task, RunPhase.Completed);
        var observer = grid.Masters[0].Observer;
        await Assert.That(observer.GetText(task, 1)).Contains("[Skipped]").And.Contains(FirstWord);
        await Assert.That(observer.GetLane(task, 1)!.Host).IsNotEqualTo(South);
    }

    /// <summary>Files of the prompt reach the orchestrator and the nodes on other hosts under their own names.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task AttachedFilesReachEveryHost()
    {
        const string Plan = FakeDriver.PlanMark + """{"tasks":[{"id":"a","node":"n1","prompt":"alpha"}]}""";
        await using var grid = await TestGrid.StartAsync(North, South);
        var content = RandomNumberGenerator.GetBytes(HostCalls.PartSize + 1);
        var hash = Convert.ToHexStringLower(SHA256.HashData(content));
        await using (var stream = new MemoryStream(content))
        {
            await HostCalls.UploadAsync(grid.Masters[0].Link, hash, stream, CancellationToken.None);
        }

        var attachment = new Attachment(hash, "../picture.png", "image/png", content.Length);
        var request = grid.Create(Plan, _first, _second) with { Attachments = [attachment, attachment] };
        _ = grid.Masters[0].Link.StartTask(request);
        await grid.Masters[0].ReachAsync(request.TaskId, RunPhase.Completed);
        foreach (var node in grid.Nodes)
        {
            var run = node.Driver.Requests.ToArray()[0];
            await Assert.That(Path.GetFileName(run.Files[0])).IsEqualTo("picture.png");
            await Assert.That(Path.GetFileName(run.Files[^1])).IsEqualTo("2-picture.png");
            await Assert.That(run.Files[0]).StartsWith(node.Folder);
            await Assert.That((await File.ReadAllBytesAsync(run.Files[0])).AsSpan().SequenceEqual(content)).IsTrue();
            await Assert.That(run.Prompt).Contains(run.Files[0]);
        }
    }

    /// <summary>A damaged file and a name that leads out of the store are refused.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task DamagedFilesAreRefused()
    {
        using var folder = new TestFolder();
        var files = new FileStore(folder.Path, TimeProvider.System);
        var content = "content"u8.ToArray();
        var wrong = Convert.ToHexStringLower(SHA256.HashData([]));
        await Assert.That(() => files.PutAsync(Guid.NewGuid(), wrong, 0, content.Length, content, CancellationToken.None)).Throws<InvalidDataException>();
        await Assert.That(files.Touch(wrong)).IsFalse();
        await Assert.That(() => files.Touch("../node.json")).Throws<InvalidDataException>();
        await Assert.That(Directory.GetFiles(folder.Path)).IsEmpty();
    }

    /// <summary>Starts a task in the project.</summary>
    /// <param name="grid">The hosts.</param>
    /// <param name="repository">The project on the first host.</param>
    /// <param name="prompt">What to do.</param>
    /// <returns>The identifier of the task.</returns>
    private static Guid Start(TestGrid grid, TestRepository repository, string prompt)
    {
        var project = new ProjectInfo(Guid.NewGuid(), "Sample", string.Empty, [new(grid.Nodes[0].Settings.Id, repository.Root)]);
        var request = grid.Create(prompt, _first, _second) with { Project = project };
        _ = grid.Masters[0].Link.StartTask(request);
        return request.TaskId;
    }

    /// <summary>Counts the copies of projects on a host.</summary>
    /// <param name="node">The host.</param>
    /// <returns>The number.</returns>
    private static int CountCopies(TestNode node) => Directory.Exists(node.Store.WorkPath) ? Directory.GetDirectories(node.Store.WorkPath).Length : 0;
}
