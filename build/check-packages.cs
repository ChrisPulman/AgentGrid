// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Checks the packages of a release: dotnet run build/check-packages.cs <folder> <version> <signed list of a stranger>
// Every package has to hold the files of the same signed list. The Windows program from the packages has to accept that list
// and to refuse the one that somebody else has signed, because a released program cannot be given another list later.
#:project ../src/AgentGrid.Core/AgentGrid.Core.csproj
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using AgentGrid.Core.Security;
using AgentGrid.Core.Updates;

const string License = "LICENSE";

const string TarExtension = ".tar.gz";

const string Tester = "win-x64";

const string Notices = "AudioNotices.txt";

// The license, audio notices and signed update list are separate from the programs in the list.
const int Documents = 3;

if (!OperatingSystem.IsWindows() || args is not [var folder, var version, var strange])
{
    await Console.Error.WriteLineAsync("Write dotnet run build/check-packages.cs <folder> <version> <signed list of a stranger> on Windows.");
    return 1;
}

var prefix = $"agentgrid-{version}-";

UpdateList? list = null;

byte[] signed = [];

var platforms = new List<string>();

foreach (var path in Array.FindAll(Directory.GetFiles(folder, $"{prefix}*"), static path => Path.GetExtension(path) is ".zip" or ".gz"))
{
    var platform = Path.GetFileName(path)[prefix.Length..].Replace(TarExtension, string.Empty, StringComparison.Ordinal).Replace(".zip", string.Empty, StringComparison.Ordinal);
    var content = path.EndsWith(TarExtension, StringComparison.Ordinal) ? await ReadTarAsync(path, $"{prefix}{platform}/") : await ReadZipAsync(path);
    if (list is null)
    {
        signed = content[UpdatePackage.FileName];
        list = JsonSerializer.Deserialize(JsonSerializer.Deserialize(signed, UpdateJsonContext.Default.SignedList)!.Content, UpdateJsonContext.Default.UpdateList)!;
    }

    Require(CryptographicOperations.FixedTimeEquals(content[UpdatePackage.FileName], signed), $"The list for {platform} is another one.");
    var files = Array.FindAll(list.Files, file => file.Platform == platform);
    Require(Array.FindAll(files, static file => file.IsNode).Length == 1, $"The list has no node for {platform}.");
    Require(content.Count == files.Length + Documents, $"The package for {platform} and the list have different files.");
    Require(content.TryGetValue(License, out var license) && license.Length > 0, $"The license for {platform} is missing or empty.");
    Require(content.TryGetValue(Notices, out var notices) && notices.Length > 0, $"The audio notices for {platform} are missing or empty.");
    foreach (var file in files)
    {
        var isListed = content.TryGetValue(file.Name, out var bytes) && Secrets.AreEqual(Convert.ToHexStringLower(SHA256.HashData(bytes)), file.Hash);
        Require(isListed, $"{file.Name} for {platform} is not the one of the list.");
    }

    platforms.Add(platform);
    await Console.Out.WriteLineAsync($"{platform}: {files.Length} files");
}

Require(list is not null && list.Version == version, $"There are no packages with a list of version {version}.");

Require(Array.TrueForAll(list.Files, file => platforms.Contains(file.Platform)), "The list names a platform that has no package.");

var place = Path.Combine(Path.GetTempPath(), $"agentgrid-packages-{Guid.NewGuid():N}");

await ZipFile.ExtractToDirectoryAsync(Path.Combine(folder, $"{prefix}{Tester}.zip"), place);

// A program that takes itself for another version than the list would be updated again and again.
foreach (var program in Directory.GetFiles(place, "*.exe"))
{
    var own = ProgramVersion.Shorten(FileVersionInfo.GetVersionInfo(program).ProductVersion ?? string.Empty);
    Require(own == version, $"{Path.GetFileName(program)} says that its version is {own}.");
}

var node = Path.Combine(place, "agentgrid-node.exe");

Require(await VerifyAsync(node, Path.Combine(place, UpdatePackage.FileName)) == 0, "The released program refuses the list of its own version.");

Require(await VerifyAsync(node, strange) == 1, "The released program accepts a list that somebody else has signed.");

Directory.Delete(place, recursive: true);

return 0;

static async Task<int> VerifyAsync(string node, string list) => (await Process.RunAsync(node, ["verify", list])).ExitCode;

static async Task<Dictionary<string, byte[]>> ReadZipAsync(string path)
{
    var content = new Dictionary<string, byte[]>();
    await using var archive = await ZipFile.OpenReadAsync(path);
    foreach (var entry in archive.Entries)
    {
        await using var stream = await entry.OpenAsync();
        content.Add(entry.FullName, await ReadAsync(stream));
    }

    return content;
}

static async Task<Dictionary<string, byte[]>> ReadTarAsync(string path, string folder)
{
    var content = new Dictionary<string, byte[]>();
    await using var compressed = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
    await using var archive = new TarReader(compressed);
    while (await archive.GetNextEntryAsync() is { } entry)
    {
        var name = entry.Name.Replace(folder, string.Empty, StringComparison.Ordinal);
        var document = name is License or Notices or UpdatePackage.FileName;
        Require(entry.EntryType == TarEntryType.RegularFile, $"{entry.Name} is not a regular file.");
        if (document)
        {
            const UnixFileMode Execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            Require((entry.Mode & Execute) == UnixFileMode.None, $"{entry.Name} should be a document.");
        }
        else
        {
            Require((entry.Mode & UnixFileMode.OtherExecute) != UnixFileMode.None, $"{entry.Name} is not executable.");
        }

        content.Add(name, await ReadAsync(entry.DataStream!));
    }

    return content;
}

static async Task<byte[]> ReadAsync(Stream stream)
{
    await using var content = new MemoryStream();
    await stream.CopyToAsync(content);
    return content.ToArray();
}

static void Require([DoesNotReturnIf(false)] bool isTrue, string problem)
{
    if (!isTrue)
    {
        throw new InvalidDataException(problem);
    }
}
