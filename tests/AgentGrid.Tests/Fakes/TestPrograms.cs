// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Updates;
using AgentGrid.Engine.Settings;
using AgentGrid.Engine.Updates;

namespace AgentGrid.Tests.Fakes;

/// <summary>Is a folder with pretend programs, and the files of the next version for them.</summary>
internal sealed class TestPrograms : IDisposable
{
    /// <summary>The content of an old program.</summary>
    internal const string Old = "old";

    /// <summary>What a new program contains.</summary>
    internal const string New = "new version";

    /// <summary>A file that the old version does not have.</summary>
    internal const string Added = "added.dll";

    /// <summary>The folder.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>Initializes a new instance of the <see cref="TestPrograms"/> class.</summary>
    public TestPrograms()
    {
        Write(ProgramFolder.NodeName, Old);
        Write(ProgramFolder.AppName, Old);
        Program = Open();
    }

    /// <summary>Gets the names of all files of the next version, in the order in which they are replaced.</summary>
    public static string[] Names { get; } = [ProgramFolder.AppName, Added, ProgramFolder.NodeName];

    /// <summary>Gets the folder.</summary>
    public string Path => _folder.Path;

    /// <summary>Gets the path of the node program.</summary>
    public string Node => System.IO.Path.Combine(Path, ProgramFolder.NodeName);

    /// <summary>Gets the record of an update that is not finished.</summary>
    public string Journal => System.IO.Path.Combine(Path, ProgramFolder.WorkName, "journal.json");

    /// <summary>Gets the programs as the program sees them that runs since the test began.</summary>
    public ProgramFolder Program { get; }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => _folder.Dispose();

    /// <summary>Describes the files of the next version.</summary>
    /// <returns>The entries of its list.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static UpdateFile[] Describe() => Array.ConvertAll(Names, static name => TestPublisher.Describe(name, New));

    /// <summary>Opens the folder as a program does that starts now.</summary>
    /// <returns>The programs.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ProgramFolder Open() => new(Node, TimeProvider.System);

    /// <summary>Reads a file.</summary>
    /// <param name="name">Its name.</param>
    /// <returns>The content, or an empty string when it is not there.</returns>
    internal string Read(string name)
    {
        var path = System.IO.Path.Combine(Path, name);
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        }
        catch (FileNotFoundException)
        {
            // The program is just replacing it.
            return string.Empty;
        }
    }

    /// <summary>Writes a file.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="content">Its content.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Write(string name, string content) => File.WriteAllText(System.IO.Path.Combine(Path, name), content);

    /// <summary>Puts the files of the next version where they wait for their turn.</summary>
    internal void Stage()
    {
        _ = Directory.CreateDirectory(Program.NextPath);
        foreach (var name in Names)
        {
            File.WriteAllText(System.IO.Path.Combine(Program.NextPath, name), New);
        }

        // The list comes last and says that all files are there.
        File.WriteAllText(System.IO.Path.Combine(Program.NextPath, UpdatePackage.FileName), Added);
    }

    /// <summary>Checks whether every file is the one of the old version.</summary>
    /// <returns>Whether it is.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool IsOld() => Read(ProgramFolder.NodeName) == Old && Read(ProgramFolder.AppName) == Old && Read(Added).Length == 0 && Read(UpdatePackage.FileName).Length == 0;

    /// <summary>Checks whether every file belongs to the new version.</summary>
    /// <returns>Whether it does.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool IsNew() => Array.TrueForAll(Names, name => Read(name) == New);

    /// <summary>Reads the record of the update.</summary>
    /// <returns>The record.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal UpdateJournal LoadJournal() => JsonSerializer.Deserialize(File.ReadAllBytes(Journal), EngineJsonContext.Default.UpdateJournal)!;

    /// <summary>Writes a record as a program does that stops right after it.</summary>
    /// <param name="journal">The record.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SaveJournal(UpdateJournal journal) => File.WriteAllBytes(Journal, JsonSerializer.SerializeToUtf8Bytes(journal, EngineJsonContext.Default.UpdateJournal));
}
