// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AgentGrid.Core.Security;
using AgentGrid.Core.Updates;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Updates;

/// <summary>
/// Replaces the programs in a folder with those of another version and puts the old ones back when the new ones do not work.
/// Every step can be repeated, so a program that was interrupted finishes the work at its next start. Only on Windows is there an instant
/// between two moves in which the place of a program is empty, because Windows does not let a file take the place of a running program.
/// </summary>
/// <param name="program">The path of the running program.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class ProgramFolder(string program, TimeProvider timeProvider)
{
    /// <summary>The folder for everything about updates. It lies next to the programs, because only there can a file take the place of another in one step.</summary>
    internal const string WorkName = "agentgrid-update";

    /// <summary>How often a new version may start without proving itself.</summary>
    private const int MaxStarts = 3;

    /// <summary>What the program looked like when it started.</summary>
    private readonly (long Size, DateTime ChangedAt) _start = Look(program, default);

    /// <summary>The file that keeps two programs from replacing files at the same time.</summary>
    private readonly string _lockPath = Path.Combine(Path.GetDirectoryName(program)!, WorkName, "lock");

    /// <summary>The file that records a replacement.</summary>
    private readonly string _journalPath = Path.Combine(Path.GetDirectoryName(program)!, WorkName, "journal.json");

    /// <summary>The file that remembers the versions that did not work.</summary>
    private readonly string _failurePath = Path.Combine(Path.GetDirectoryName(program)!, WorkName, "failed.json");

    /// <summary>Gets the name of the node program.</summary>
    public static string NodeName { get; } = OperatingSystem.IsWindows() ? "agentgrid-node.exe" : "agentgrid-node";

    /// <summary>Gets the name of the desktop application.</summary>
    public static string AppName { get; } = OperatingSystem.IsWindows() ? "AgentGrid.exe" : "AgentGrid";

    /// <summary>Gets the folder.</summary>
    public string Location { get; } = Path.GetDirectoryName(program)!;

    /// <summary>Gets the folder for updates.</summary>
    public string WorkPath { get; } = Path.Combine(Path.GetDirectoryName(program)!, WorkName);

    /// <summary>Gets the folder for the files of a new version.</summary>
    public string NextPath { get; } = Path.Combine(Path.GetDirectoryName(program)!, WorkName, "next");

    /// <summary>Gets a value indicating whether the desktop application is here as well.</summary>
    public bool HasApp => File.Exists(Path.Combine(Location, AppName));

    /// <summary>Gets a value indicating whether a new version still has to prove itself.</summary>
    public bool IsOnTrial => Load(_journalPath, EngineJsonContext.Default.UpdateJournal) is not null;

    /// <summary>Gets a value indicating whether the program on the disk is not the running one any more.</summary>
    public bool IsReplaced => Look(program, _start) != _start;

    /// <summary>Checks whether this user may replace the programs.</summary>
    /// <returns>Whether they may.</returns>
    internal bool CanChange()
    {
        try
        {
            using var probe = new FileStream(
                Path.Combine(Location, $"agentgrid-{Guid.NewGuid():N}.tmp"),
                new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Options = FileOptions.DeleteOnClose });
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Loads the versions that did not work here.</summary>
    /// <returns>The versions.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal UpdateFailure[] LoadFailures() => Load(_failurePath, EngineJsonContext.Default.UpdateFailureArray) ?? [];

    /// <summary>Remembers a version that did not work, as far as the disk allows it.</summary>
    /// <param name="version">The version.</param>
    /// <param name="problem">What was wrong.</param>
    internal void SaveFailure(string version, string problem)
    {
        try
        {
            PrivateFile.CreateFolder(WorkPath);
            var others = Array.FindAll(LoadFailures(), failure => failure.Version != version);
            Save(_failurePath, [.. others, new(version, problem, timeProvider.GetUtcNow())], EngineJsonContext.Default.UpdateFailureArray);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A full disk must not end the work of the node. The version is tried again then.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Looks at the last update before the program does anything else. Only the program that runs the node calls this, once.</summary>
    /// <returns>How to go on.</returns>
    internal async Task<ProgramStart> BeginAsync()
    {
        if (!Directory.Exists(WorkPath) || !CanChange())
        {
            return ProgramStart.Normal;
        }

        try
        {
            await using var gate = await LockAsync().ConfigureAwait(false);
            var journal = Load(_journalPath, EngineJsonContext.Default.UpdateJournal);
            switch (journal)
            {
                case null:
                    {
                        CleanUp();
                        return ProgramStart.Normal;
                    }

                case { Phase: UpdatePhase.Switching }:
                    {
                        await FinishSwitchAsync(journal).ConfigureAwait(false);
                        return ProgramStart.Restart;
                    }

                case { Phase: UpdatePhase.Returning }:
                    {
                        await FinishReturnAsync(journal).ConfigureAwait(false);
                        return ProgramStart.Restart;
                    }

                default:
                    {
                        return await TryAsync(journal).ConfigureAwait(false);
                    }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next start tries again. Until then the program that is here does its work.
            System.Diagnostics.Debug.WriteLine(exception.Message);
            return ProgramStart.Normal;
        }
    }

    /// <summary>Replaces the programs with the files in <see cref="NextPath"/>. When that fails, the old ones are back.</summary>
    /// <param name="version">The new version.</param>
    /// <returns>A task that ends when the new version is in place.</returns>
    /// <exception cref="IOException">The files cannot be replaced.</exception>
    internal async Task SwitchAsync(string version)
    {
        await using var gate = await LockAsync().ConfigureAwait(false);
        if (IsOnTrial)
        {
            throw new IOException("The last update is not finished yet.");
        }

        if (!File.Exists(Path.Combine(NextPath, UpdatePackage.FileName)))
        {
            throw new IOException("The new version is not complete.");
        }

        var files = List(NextPath);
        var journal = new UpdateJournal(
            UpdatePhase.Switching,
            version,
            $"previous-{timeProvider.GetUtcNow().ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture)}",
            files,
            Array.FindAll(files, name => !File.Exists(Path.Combine(Location, name))),
            Hash(Path.Combine(NextPath, NodeName)),
            0,
            string.Empty);
        Save(_journalPath, journal, EngineJsonContext.Default.UpdateJournal);
        await FinishSwitchAsync(journal).ConfigureAwait(false);
    }

    /// <summary>Keeps the new version, because it works. When that cannot be recorded now, the next start of the program does it.</summary>
    /// <returns>A task that ends when that is recorded.</returns>
    internal async Task ConfirmAsync()
    {
        if (!IsOnTrial)
        {
            return;
        }

        try
        {
            await AcceptAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A version that works must not stop because of a full disk or a virus scanner.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Does not count the last start, because the program was told to stop before it could prove itself.</summary>
    /// <returns>A task that ends when that is recorded.</returns>
    internal async Task ForgiveAsync()
    {
        if (!IsOnTrial || !CanChange())
        {
            return;
        }

        await using var gate = await LockAsync().ConfigureAwait(false);
        if (Load(_journalPath, EngineJsonContext.Default.UpdateJournal) is { Phase: UpdatePhase.Trial, Starts: > 0 } journal)
        {
            Save(_journalPath, journal with { Starts = journal.Starts - 1 }, EngineJsonContext.Default.UpdateJournal);
        }
    }

    /// <summary>Puts the old version back.</summary>
    /// <param name="problem">What is wrong with the new one.</param>
    /// <returns>Whether the old version is back.</returns>
    internal async Task<bool> ReturnAsync(string problem)
    {
        await using var gate = await LockAsync().ConfigureAwait(false);
        if (Load(_journalPath, EngineJsonContext.Default.UpdateJournal) is not { Phase: UpdatePhase.Trial } journal)
        {
            return false;
        }

        await ReturnAsync(journal, problem).ConfigureAwait(false);
        return true;
    }

    /// <summary>Reads what a file looks like.</summary>
    /// <param name="path">The file.</param>
    /// <param name="missing">What to say when it is not there, as in the moment in which another one takes its place.</param>
    /// <returns>Its size and when it was changed.</returns>
    private static (long Size, DateTime ChangedAt) Look(string path, (long Size, DateTime ChangedAt) missing)
    {
        var file = new FileInfo(path);
        return file.Exists ? (file.Length, file.LastWriteTimeUtc) : missing;
    }

    /// <summary>Computes the hash of a file.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The hash, or an empty string when the file is not there.</returns>
    private static string Hash(string path)
    {
        if (!File.Exists(path))
        {
            return string.Empty;
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>Reads a record. A damaged one counts as none, because it must never keep a program from starting.</summary>
    /// <typeparam name="T">The type of the record.</typeparam>
    /// <param name="path">The file.</param>
    /// <param name="type">How to read it.</param>
    /// <returns>The record, or <see langword="null"/>.</returns>
    private static T? Load<T>(string path, JsonTypeInfo<T> type)
        where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllBytes(path), type) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Writes a record.</summary>
    /// <typeparam name="T">The type of the record.</typeparam>
    /// <param name="path">The file.</param>
    /// <param name="value">The record.</param>
    /// <param name="type">How to write it.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Save<T>(string path, T value, JsonTypeInfo<T> type) => PrivateFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(value, type));

    /// <summary>Moves a file. On Linux and macOS it can take the place of a running program.</summary>
    /// <param name="source">The file.</param>
    /// <param name="target">Its new place.</param>
    /// <returns>A task that ends when the file is there.</returns>
    private static async Task MoveAsync(string source, string target) => _ = await Persistence.RunAsync(
        () =>
        {
            File.Move(source, target, overwrite: !OperatingSystem.IsWindows());
            return Task.FromResult(true);
        },
        CancellationToken.None).ConfigureAwait(false);

    /// <summary>Lets a file take the place of another one, which is kept. The place is empty only for an instant, and the other one comes back when the new one cannot be moved.</summary>
    /// <param name="next">The file.</param>
    /// <param name="current">The place.</param>
    /// <param name="away">Where the other one goes.</param>
    /// <returns>A task that ends when the file is there.</returns>
    private static async Task SwapAsync(string next, string current, string away) => _ = await Persistence.RunAsync(
        () =>
        {
            Swap(next, current, away);
            return Task.FromResult(true);
        },
        CancellationToken.None).ConfigureAwait(false);

    /// <summary>Tries that once. When it does not work, for example because a virus scanner reads the file, the old one is back.</summary>
    /// <param name="next">The file.</param>
    /// <param name="current">The place.</param>
    /// <param name="away">Where the other one goes.</param>
    private static void Swap(string next, string current, string away)
    {
        if (File.Exists(current) && !File.Exists(away))
        {
            File.Move(current, away);
        }

        try
        {
            File.Move(next, current);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (!File.Exists(current) && File.Exists(away))
            {
                File.Move(away, current);
            }

            throw;
        }
    }

    /// <summary>Copies a program that still has to be there, and makes sure that the copy survives a power cut.</summary>
    /// <param name="source">The program.</param>
    /// <param name="target">The copy. Its name appears only when it is complete.</param>
    private static void Keep(string source, string target)
    {
        var part = $"{target}.part";
        try
        {
            File.Copy(source, part, overwrite: true);
            using (var copy = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                RandomAccess.FlushToDisk(copy.SafeFileHandle);
            }

            File.Move(part, target);
        }
        catch (IOException)
        {
            // Half a copy may have taken the last free space, which going back needs.
            File.Delete(part);
            throw;
        }
    }

    /// <summary>Puts the names of new files in the order in which they are installed. As long as the node program is the old one, it can still finish or take back the rest.</summary>
    /// <param name="folder">The folder with the files.</param>
    /// <returns>The names.</returns>
    private static string[] List(string folder)
    {
        var names = Array.ConvertAll<string, string>(Directory.GetFiles(folder), Path.GetFileName!);
        Array.Sort(names, static (left, right) => (left == NodeName).CompareTo(right == NodeName));
        return names;
    }

    /// <summary>Gives up the old version for the new one.</summary>
    /// <returns>A task that ends when that is recorded.</returns>
    private async Task AcceptAsync()
    {
        await using var gate = await LockAsync().ConfigureAwait(false);
        if (Load(_journalPath, EngineJsonContext.Default.UpdateJournal) is not { Phase: UpdatePhase.Trial } journal)
        {
            return;
        }

        File.Delete(_journalPath);
        CleanUp();

        // What was wrong with older versions does not matter any more.
        var newer = Array.FindAll(LoadFailures(), failure => ReleaseVersion.IsNewer(failure.Version, journal.Version));
        if (newer.Length == 0)
        {
            File.Delete(_failurePath);
            return;
        }

        Save(_failurePath, newer, EngineJsonContext.Default.UpdateFailureArray);
    }

    /// <summary>Opens the file that only one program can open.</summary>
    /// <returns>The file.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task<FileStream> OpenLockAsync() => Task.FromResult(new FileStream(_lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));

    /// <summary>Waits until no other program replaces files here.</summary>
    /// <returns>What to dispose at the end.</returns>
    private Task<FileStream> LockAsync()
    {
        PrivateFile.CreateFolder(WorkPath);
        return Persistence.RunAsync(OpenLockAsync, CancellationToken.None);
    }

    /// <summary>Counts a start of a new version, and gives up on it when there were too many.</summary>
    /// <param name="journal">The record.</param>
    /// <returns>How to go on.</returns>
    private async Task<ProgramStart> TryAsync(UpdateJournal journal)
    {
        if (!Secrets.AreEqual(journal.Program, Hash(Path.Combine(Location, NodeName))))
        {
            // Somebody has installed another version by hand. The record is not about that one.
            File.Delete(_journalPath);
            CleanUp();
            return ProgramStart.Normal;
        }

        if (journal.Starts >= MaxStarts)
        {
            await ReturnAsync(journal, "The new version stopped again and again after its start.").ConfigureAwait(false);
            return ProgramStart.Restart;
        }

        Save(_journalPath, journal with { Starts = journal.Starts + 1 }, EngineJsonContext.Default.UpdateJournal);
        return ProgramStart.Trial;
    }

    /// <summary>Replaces the files that still have to be replaced.</summary>
    /// <param name="journal">The record.</param>
    /// <returns>A task that ends when the new version is in place.</returns>
    /// <exception cref="IOException">The files cannot be replaced. The old ones are back.</exception>
    private async Task FinishSwitchAsync(UpdateJournal journal)
    {
        try
        {
            _ = Directory.CreateDirectory(Path.Combine(WorkPath, journal.Previous));
            foreach (var name in journal.Files)
            {
                await ReplaceAsync(name, journal.Previous).ConfigureAwait(false);
            }

            Save(_journalPath, journal with { Phase = UpdatePhase.Trial }, EngineJsonContext.Default.UpdateJournal);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await ReturnAsync(journal, $"The programs could not be replaced: {exception.Message}").ConfigureAwait(false);
            throw new IOException(exception.Message, exception);
        }
    }

    /// <summary>Replaces one file and keeps the old one.</summary>
    /// <param name="name">The file.</param>
    /// <param name="previous">The folder for the old one.</param>
    /// <returns>A task that ends when the new file is in place.</returns>
    private async Task ReplaceAsync(string name, string previous)
    {
        var (next, current, old) = (Path.Combine(NextPath, name), Path.Combine(Location, name), Path.Combine(WorkPath, previous, name));
        if (!File.Exists(next))
        {
            // It was replaced before a crash.
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            await SwapAsync(next, current, old).ConfigureAwait(false);
            return;
        }

        if (File.Exists(current) && !File.Exists(old))
        {
            // A copy leaves no moment without a program.
            Keep(current, old);
        }

        await MoveAsync(next, current).ConfigureAwait(false);
    }

    /// <summary>Puts the old version back.</summary>
    /// <param name="journal">The record.</param>
    /// <param name="problem">What is wrong with the new one.</param>
    /// <returns>A task that ends when the old version is back.</returns>
    private Task ReturnAsync(UpdateJournal journal, string problem)
    {
        var record = journal with { Phase = UpdatePhase.Returning, Problem = problem };
        Save(_journalPath, record, EngineJsonContext.Default.UpdateJournal);
        return FinishReturnAsync(record);
    }

    /// <summary>Puts the old files back that are not back yet.</summary>
    /// <param name="journal">The record.</param>
    /// <returns>A task that ends when the old version is back.</returns>
    private async Task FinishReturnAsync(UpdateJournal journal)
    {
        var bin = Path.Combine(WorkPath, $"{journal.Previous}-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(bin);
        foreach (var name in journal.Files)
        {
            var (current, old) = (Path.Combine(Location, name), Path.Combine(WorkPath, journal.Previous, name));
            var isNew = Array.IndexOf(journal.Added, name) >= 0 && !File.Exists(Path.Combine(NextPath, name));
            if (File.Exists(old))
            {
                await (OperatingSystem.IsWindows() ? SwapAsync(old, current, Path.Combine(bin, name)) : MoveAsync(old, current)).ConfigureAwait(false);
            }
            else if (isNew && File.Exists(current))
            {
                await MoveAsync(current, Path.Combine(bin, name)).ConfigureAwait(false);
            }
        }

        SaveFailure(journal.Version, journal.Problem);
        File.Delete(_journalPath);
        CleanUp();
    }

    /// <summary>Deletes the files of other versions. A program that still runs keeps its file until a later start.</summary>
    private void CleanUp()
    {
        foreach (var folder in Directory.GetDirectories(WorkPath))
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine(exception.Message);
            }
        }
    }
}
