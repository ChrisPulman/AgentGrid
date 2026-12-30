// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Packs the native programs for a release: dotnet run build/package.cs <runtime identifier> <version> [output folder]
// The signed list of build/list-update.cs has to lie next to the programs, or masters could not update anybody with them.
// Windows gets a zip file and an installer. The other systems get a tar file, which keeps the programs executable.
using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.CompilerServices;

const int VersionPart = 1;

const int OutputPart = 2;

const string License = "LICENSE";

const string Notices = "AudioNotices.txt";

const string List = "agentgrid.update";

const string Windows = "win-";

const UnixFileMode Document = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

const UnixFileMode Program = Document | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

if (args.Length <= VersionPart || !Version.TryParse(args[VersionPart].Split('-')[0], out var numbers) || numbers.Build < 0 || numbers.Revision >= 0)
{
    await Console.Error.WriteLineAsync("Write dotnet run build/package.cs <runtime identifier> <version> [output folder]. A version has three numbers, such as 1.2.3 or 1.2.3-rc.4.");
    return 1;
}

var runtime = args[0];

var version = args[VersionPart];

var root = Path.GetFullPath(Path.Combine(GetFolder(), ".."));

var programs = Path.Combine(root, "artifacts", runtime);

var output = args.Length > OutputPart ? Path.GetFullPath(args[OutputPart]) : Path.Combine(root, "artifacts", "release");

if (!File.Exists(Path.Combine(programs, List)))
{
    await Console.Error.WriteLineAsync($"{Path.Combine(programs, List)} is missing. Run build/list-update.cs first.");
    return 1;
}

_ = Directory.CreateDirectory(output);

// Files for debuggers stay out.
string[] files =
[
    .. Array.FindAll(Directory.GetFiles(programs), static file => Path.GetExtension(file) is not (".pdb" or ".dbg")),
    Path.Combine(root, License),
    Path.Combine(root, "installer", Notices),
];

var name = $"agentgrid-{version}-{runtime}";

if (!runtime.StartsWith(Windows, StringComparison.Ordinal))
{
    await using var target = File.Create(Path.Combine(output, $"{name}.tar.gz"));
    await using var compressed = new GZipStream(target, CompressionLevel.SmallestSize);
    await using var archive = new TarWriter(compressed);
    foreach (var file in files)
    {
        // Windows, where the packages are made, does not know which files are programs.
        await using var content = File.OpenRead(file);
        await archive.WriteEntryAsync(new PaxTarEntry(TarEntryType.RegularFile, $"{name}/{Path.GetFileName(file)}")
        {
            DataStream = content,
            Mode = Path.GetFileName(file) is License or Notices or List ? Document : Program,
            ModificationTime = File.GetLastWriteTimeUtc(file),
        });
    }

    return 0;
}

File.Delete(Path.Combine(output, $"{name}.zip"));

await using (var archive = await ZipFile.OpenAsync(Path.Combine(output, $"{name}.zip"), ZipArchiveMode.Create))
{
    foreach (var file in files)
    {
        _ = await archive.CreateEntryFromFileAsync(file, Path.GetFileName(file), CompressionLevel.SmallestSize);
    }
}

string[] arguments =
[
    "build", Path.Combine(root, "installer", "AgentGrid.Installer.wixproj"), "-c", "Release", "--nologo",
    $"-p:Platform={runtime[Windows.Length..]}", $"-p:ProductVersion={numbers}", $"-p:PackageVersion={version}", $"-p:Programs={programs}", "-o", output,
];

var status = await Process.RunAsync("dotnet", arguments);

return status.ExitCode;

static string GetFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
