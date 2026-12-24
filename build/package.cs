// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Packs the native programs for a release: dotnet run build/package.cs <runtime identifier> <version> [output folder]
// Windows gets a zip file and an installer. The other systems get a tar file, which keeps the programs executable.
using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.CompilerServices;

const int VersionPart = 1;

const int OutputPart = 2;

const string License = "LICENSE";

const string Windows = "win-";

if (args.Length <= VersionPart || !Version.TryParse(args[VersionPart], out var version) || version.Build < 0 || version.Revision >= 0)
{
    await Console.Error.WriteLineAsync("Write dotnet run build/package.cs <runtime identifier> <version> [output folder]. A version has three numbers, such as 1.2.3.");
    return 1;
}

var runtime = args[0];

var root = Path.GetFullPath(Path.Combine(GetFolder(), ".."));

var programs = Path.Combine(root, "artifacts", runtime);

var output = args.Length > OutputPart ? Path.GetFullPath(args[OutputPart]) : Path.Combine(root, "artifacts", "release");

_ = Directory.CreateDirectory(output);

// Files for debuggers stay out.
string[] files = [.. Array.FindAll(Directory.GetFiles(programs), static file => Path.GetExtension(file) is not (".pdb" or ".dbg")), Path.Combine(root, License)];

var name = $"agentgrid-{version}-{runtime}";

if (!runtime.StartsWith(Windows, StringComparison.Ordinal))
{
    await using var target = File.Create(Path.Combine(output, $"{name}.tar.gz"));
    await using var compressed = new GZipStream(target, CompressionLevel.SmallestSize);
    await using var archive = new TarWriter(compressed);
    foreach (var file in files)
    {
        await archive.WriteEntryAsync(file, $"{name}/{Path.GetFileName(file)}");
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
    $"-p:Platform={runtime[Windows.Length..]}", $"-p:ProductVersion={version}", $"-p:Programs={programs}", "-o", output,
];

var status = await Process.RunAsync("dotnet", arguments);

return status.ExitCode;

static string GetFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
