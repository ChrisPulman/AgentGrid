// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Updates;
using AgentGrid.Engine.Updates;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests how programs are replaced and put back, also after a power cut at any moment.</summary>
internal sealed class ProgramFolderTests
{
    /// <summary>How often a new version may start before it has to have proven itself.</summary>
    private const int MaxStarts = 3;

    /// <summary>Why a version is taken back.</summary>
    private const string Problem = "It does not work.";

    /// <summary>A new version takes the place of the old one, proves itself and stays.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NewVersionStaysWhenItWorks()
    {
        using var programs = new TestPrograms();
        programs.Stage();
        await Assert.That(programs.Program.IsReplaced).IsFalse();
        await programs.Program.SwitchAsync(TestPublisher.Newer);

        await Assert.That(programs.IsNew()).IsTrue();
        await Assert.That(programs.Program.IsReplaced).IsTrue();
        var next = programs.Open();
        await Assert.That(await next.BeginAsync()).IsEqualTo(ProgramStart.Trial);
        await Assert.That(next.IsOnTrial).IsTrue();
        await next.ConfirmAsync();

        await Assert.That(next.IsOnTrial).IsFalse();
        await Assert.That(Directory.GetDirectories(next.WorkPath)).IsEmpty();
        await Assert.That(await next.BeginAsync()).IsEqualTo(ProgramStart.Normal);
        await Assert.That(programs.IsNew()).IsTrue();
    }

    /// <summary>A version that stops again and again makes room for the old one, which remembers it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OldVersionReturnsWhenTheNewOneStops()
    {
        using var programs = new TestPrograms();
        programs.Stage();
        await programs.Program.SwitchAsync(TestPublisher.Newer);
        for (var start = 0; start < MaxStarts; start++)
        {
            await Assert.That(await programs.Open().BeginAsync()).IsEqualTo(ProgramStart.Trial);
        }

        await Assert.That(await programs.Open().BeginAsync()).IsEqualTo(ProgramStart.Restart);
        await Assert.That(programs.IsOld()).IsTrue();
        var old = programs.Open();
        await Assert.That(await old.BeginAsync()).IsEqualTo(ProgramStart.Normal);
        await Assert.That(old.LoadFailures()[0].Version).IsEqualTo(TestPublisher.Newer);

        // Another version can come later.
        programs.Stage();
        await old.SwitchAsync("99.2.0");
        await programs.Open().ConfirmAsync();
        await Assert.That(programs.IsNew()).IsTrue();
        await Assert.That(old.LoadFailures()).IsEmpty();
    }

    /// <summary>A program that is told to stop before it could prove itself does not count against its version.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OrderlyStopsDoNotCount()
    {
        using var programs = new TestPrograms();
        programs.Stage();
        await programs.Program.SwitchAsync(TestPublisher.Newer);
        for (var start = 0; start <= MaxStarts; start++)
        {
            var program = programs.Open();
            await Assert.That(await program.BeginAsync()).IsEqualTo(ProgramStart.Trial);
            await program.ForgiveAsync();
        }

        await Assert.That(programs.IsNew()).IsTrue();
    }

    /// <summary>After a power cut while the files are replaced, the next start finishes the work.</summary>
    /// <param name="done">How many steps were done before the power cut. Each file takes two: the old one leaves, the new one comes.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    [Arguments(4)]
    [Arguments(5)]
    [Arguments(6)]
    [Arguments(7)]
    [Arguments(8)]
    internal async Task SwitchIsFinishedAfterAPowerCut(int done)
    {
        using var programs = new TestPrograms();
        programs.Stage();
        await Assert.That(programs.Program.CanChange()).IsTrue();
        await CutAsync(programs, done);

        await Assert.That(await programs.Open().BeginAsync()).IsEqualTo(ProgramStart.Restart);
        await Assert.That(programs.IsNew()).IsTrue();
        await Assert.That(await programs.Open().BeginAsync()).IsEqualTo(ProgramStart.Trial);
        await Assert.That(await programs.Open().ReturnAsync(Problem)).IsTrue();
        await Assert.That(programs.IsOld()).IsTrue();
    }

    /// <summary>After a power cut while the old files come back, the next start finishes that.</summary>
    /// <param name="done">How many files were back before the power cut.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    internal async Task ReturnIsFinishedAfterAPowerCut(int done)
    {
        using var programs = new TestPrograms();
        programs.Stage();
        await programs.Program.SwitchAsync(TestPublisher.Newer);
        var journal = programs.LoadJournal();
        programs.SaveJournal(journal with { Phase = UpdatePhase.Returning, Problem = Problem });
        var previous = Path.Combine(programs.Program.WorkPath, journal.Previous);
        foreach (var name in journal.Files.AsSpan(0, done).ToArray())
        {
            var (old, current) = (Path.Combine(previous, name), Path.Combine(programs.Path, name));
            File.Delete(current);
            if (File.Exists(old))
            {
                File.Move(old, current);
            }
        }

        await Assert.That(await programs.Open().BeginAsync()).IsEqualTo(ProgramStart.Restart);
        await Assert.That(programs.IsOld()).IsTrue();
        await Assert.That(programs.Open().LoadFailures()[0].Problem).IsEqualTo(Problem);
    }

    /// <summary>When somebody installs AgentGrid by hand in between, that version stays.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InstallationByHandWins()
    {
        using var programs = new TestPrograms();
        programs.Stage();
        await programs.Program.SwitchAsync(TestPublisher.Newer);
        programs.Write(ProgramFolder.NodeName, "installed by hand");

        await Assert.That(await programs.Open().BeginAsync()).IsEqualTo(ProgramStart.Normal);
        await Assert.That(programs.Read(ProgramFolder.NodeName)).IsEqualTo("installed by hand");
        await Assert.That(File.Exists(programs.Journal)).IsFalse();
    }

    /// <summary>A damaged record never keeps the program from starting.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DamagedRecordIsIgnored()
    {
        using var programs = new TestPrograms();
        programs.Stage();
        await programs.Program.SwitchAsync(TestPublisher.Newer);
        await File.WriteAllTextAsync(programs.Journal, "{ \"phase\"");

        await Assert.That(await programs.Open().BeginAsync()).IsEqualTo(ProgramStart.Normal);
        await Assert.That(programs.IsNew()).IsTrue();
    }

    /// <summary>When a file cannot be replaced, nothing has changed.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task FailedSwitchChangesNothing()
    {
        using var programs = new TestPrograms();
        programs.Stage();

        // A folder is in the way of a new file.
        var obstacle = Path.Combine(programs.Path, TestPrograms.Added);
        _ = Directory.CreateDirectory(Path.Combine(obstacle, "full"));

        await Assert.That(async () => await programs.Program.SwitchAsync(TestPublisher.Newer)).Throws<IOException>();
        await Assert.That(programs.IsOld()).IsTrue();
        await Assert.That(Directory.Exists(obstacle)).IsTrue();
        await Assert.That(await programs.Open().BeginAsync()).IsEqualTo(ProgramStart.Normal);
        await Assert.That(programs.Open().LoadFailures()[0].Version).IsEqualTo(TestPublisher.Newer);
    }

    /// <summary>Two masters with a different version each that does not work here do not make the host try them in turn for ever.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task EveryFailureIsRemembered()
    {
        const string Other = "99.2.0";
        const string Good = "99.1.5";
        using var programs = new TestPrograms();
        programs.Program.SaveFailure(TestPublisher.Newer, "An older problem.");
        programs.Program.SaveFailure(Other, Problem);
        programs.Program.SaveFailure(TestPublisher.Newer, Problem);
        await Assert.That(Array.ConvertAll(programs.Open().LoadFailures(), static failure => failure.Version)).IsEquivalentTo([Other, TestPublisher.Newer]);
        await Assert.That(programs.Open().LoadFailures()[1].Problem).IsEqualTo(Problem);

        // What was wrong with older versions does not matter once a newer one works.
        programs.Stage();
        await programs.Program.SwitchAsync(Good);
        await programs.Open().ConfirmAsync();
        await Assert.That(programs.Open().LoadFailures()).HasSingleItem();
        await Assert.That(programs.Open().LoadFailures()[0].Version).IsEqualTo(Other);
    }

    /// <summary>While another program reads a new file, Windows cannot move it. The old program is back in its place until that works.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReaderDelaysTheSwitch()
    {
        using var programs = new TestPrograms();
        programs.Stage();
        Task work;
        await using (new FileStream(Path.Combine(programs.Program.NextPath, ProgramFolder.NodeName), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            work = programs.Program.SwitchAsync(TestPublisher.Newer);
            await Wait.UntilAsync(() => programs.Read(ProgramFolder.AppName) == TestPrograms.New);
            await Wait.UntilAsync(() => work.IsCompleted || programs.Read(ProgramFolder.NodeName) == TestPrograms.Old);
        }

        await work;
        await Assert.That(programs.IsNew()).IsTrue();
    }

    /// <summary>Files that are not complete never take the place of the programs.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnfinishedFilesAreNotInstalled()
    {
        using var programs = new TestPrograms();
        programs.Stage();
        File.Delete(Path.Combine(programs.Program.NextPath, UpdatePackage.FileName));

        await Assert.That(async () => await programs.Program.SwitchAsync(TestPublisher.Newer)).Throws<IOException>().WithMessageContaining("not complete");
        await Assert.That(programs.IsOld()).IsTrue();
        await Assert.That(File.Exists(programs.Journal)).IsFalse();
    }

    /// <summary>Replaces files up to a moment, in the way the program does it.</summary>
    /// <param name="programs">The programs.</param>
    /// <param name="steps">How many steps to do.</param>
    /// <returns>A task that ends when the power is off.</returns>
    private static async Task CutAsync(TestPrograms programs, int steps)
    {
        const int StepsPerFile = 2;

        // A complete switch in a second folder says what the record looks like.
        using var model = new TestPrograms();
        model.Stage();
        await model.Program.SwitchAsync(TestPublisher.Newer);
        var journal = model.LoadJournal() with { Phase = UpdatePhase.Switching };
        programs.SaveJournal(journal);
        var previous = Path.Combine(programs.Program.WorkPath, journal.Previous);
        _ = Directory.CreateDirectory(previous);
        for (var step = 0; step < steps; step++)
        {
            var name = journal.Files[step / StepsPerFile];
            var (current, next) = (Path.Combine(programs.Path, name), Path.Combine(programs.Program.NextPath, name));
            if (step % StepsPerFile != 0)
            {
                File.Move(next, current);
            }
            else if (File.Exists(current))
            {
                File.Move(current, Path.Combine(previous, name));
            }
        }
    }
}
