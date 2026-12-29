// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Prepares resources for a RID build of Master. Run from AgentGrid's SDK directory, never the server's global.json.
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;

const string License = "LICENSE";

const string BuildProfile = "self-contained-single-file-testing-v1";

if (args is not [var runtime, var destination, var localSource]
    || runtime is not ("win-x64" or "win-arm64" or "linux-x64" or "linux-arm64" or "osx-x64" or "osx-arm64"))
{
    await Console.Error.WriteLineAsync("Computer-run requires a supported desktop RID: win-x64, win-arm64, linux-x64, linux-arm64, osx-x64 or osx-arm64.");
    return 1;
}

var root = Path.GetFullPath(Path.Combine(GetFolder(), ".."));

using var pin = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(root, "build", "computer-run.json")));

var repository = pin.RootElement.GetProperty("repository").GetString()!;

var revision = pin.RootElement.GetProperty("revision").GetString()!;

if (repository != "https://github.com/ChrisPulman/CodexComputerRunMCPServer.git"
    || !IsRevision(revision))
{
    throw new InvalidDataException("Computer-run requires the approved repository and a full 40-character commit pin.");
}

destination = Path.GetFullPath(destination);

_ = Directory.CreateDirectory(destination);

// Multiple project evaluations can request the same RID. Hold a cross-process lock through verification and copying.
await using var bundleLock = await LockAsync(Path.Combine(destination, ".lock"));

var fileName = runtime.StartsWith("win-", StringComparison.Ordinal) ? "CodexComputerRunMCPServer.exe" : "CodexComputerRunMCPServer";

var payload = Path.Combine(destination, "payload");

var metadata = Path.Combine(destination, "manifest.json");

if (localSource.Length == 0 && File.Exists(payload) && File.Exists(metadata) && File.Exists(Path.Combine(destination, License)))
{
    using var cached = JsonDocument.Parse(await File.ReadAllTextAsync(metadata));
    var entry = cached.RootElement;
    if (entry.TryGetProperty("buildProfile", out var profile) && profile.GetString() == BuildProfile
        && entry.GetProperty("schemaVersion").GetInt32() == 1
        && entry.GetProperty("sourceRepository").GetString() == repository
        && entry.GetProperty(nameof(fileName)).GetString() == fileName
        && entry.GetProperty("sourceRevision").GetString() == revision
        && entry.GetProperty("runtimeIdentifier").GetString() == runtime
        && entry.GetProperty("sha256").GetString() == await HashAsync(payload))
    {
        return 0;
    }
}

// Keep upstream sources outside AgentGrid: otherwise its parent .editorconfig changes upstream analyzer severity.
var userCache = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);

if (!Path.IsPathFullyQualified(userCache))
{
    throw new InvalidOperationException("A user-specific build cache directory is required for computer-run.");
}

var cache = Path.Combine(userCache, "AgentGrid", "BuildCache", "computer-run", revision);

var source = localSource.Length == 0 ? cache : Path.GetFullPath(localSource);

_ = Directory.CreateDirectory(Path.GetDirectoryName(cache)!);

await using var sourceLock = await LockAsync($"{cache}.lock");

if (localSource.Length == 0 && !Directory.Exists(Path.Combine(source, ".git")))
{
    _ = Directory.CreateDirectory(source);
    await RunAsync("git", ["init", source], root);
    await RunAsync("git", ["-C", source, "remote", "add", "origin", repository], root);
    await RunAsync("git", ["-C", source, "fetch", "--depth", "1", "origin", revision], root);
    await RunAsync("git", ["-C", source, "checkout", "--detach", "FETCH_HEAD"], root);
}

var actual = await ReadAsync("git", ["-C", source, "rev-parse", "HEAD"], root);

if (!string.Equals(actual, revision, StringComparison.OrdinalIgnoreCase)
    || (await ReadAsync("git", ["-C", source, "status", "--porcelain", "--untracked-files=all", "--ignored"], root)).Length != 0)
{
    throw new InvalidDataException("Computer-run source must be clean and match build/computer-run.json exactly, including local source overrides.");
}

var work = Path.Combine(destination, $"work-{Guid.NewGuid():N}");

try
{
    var output = Path.Combine(work, "publish");

    // Keep cwd at AgentGrid to use its SDK 11, which can target net10.0. The source repo pins a different SDK.
    await RunAsync(
        Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
        [
        "publish", Path.Combine(source, "src", "CodexComputerRunMCPServer", "CodexComputerRunMCPServer.csproj"),
        "-c", "Release", "-r", runtime, "-o", output, "--nologo", "--artifacts-path", Path.Combine(work, "build"),
        "-p:PublishAot=false", "-p:PublishTrimmed=false", "-p:PublishSingleFile=true", "-p:SelfContained=true",
        "-p:IncludeNativeLibrariesForSelfExtract=true", "-p:ComputerRunEmbedded=true",
        "-p:PublishReadyToRun=false", "-p:DebugType=None", "-p:DebugSymbols=false",
    ],
        root);
    var executable = Path.Combine(output, fileName);
    if (!File.Exists(executable) || HasOtherFiles(output, executable))
    {
        throw new InvalidDataException("Computer-run publish must contain exactly one self-contained executable; no runtime files may be omitted.");
    }

    File.Copy(executable, payload, overwrite: true);
    File.Copy(Path.Combine(source, License), Path.Combine(destination, License), overwrite: true);
    await using var stream = File.Create(metadata);
    await using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
    writer.WriteStartObject();
    writer.WriteNumber("schemaVersion", 1);
    writer.WriteString("buildProfile", BuildProfile);
    writer.WriteString("runtimeIdentifier", runtime);
    writer.WriteString("fileName", fileName);
    writer.WriteString("sha256", await HashAsync(payload));
    writer.WriteString("sourceRevision", revision);
    writer.WriteString("sourceRepository", repository);
    writer.WriteEndObject();
    await writer.FlushAsync();
}
finally
{
    if (Directory.Exists(work))
    {
        Directory.Delete(work, recursive: true);
    }
}

return 0;

static string GetFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

static async Task<string> HashAsync(string file)
{
    await using var stream = File.OpenRead(file);
    return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream));
}

static async Task<FileStream> LockAsync(string path)
{
    const int MaximumAttempts = 600;

    var attempt = 0;
    while (true)
    {
        try
        {
            return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException) when (attempt < MaximumAttempts)
        {
            attempt++;
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
    }
}

static bool IsRevision(string value)
{
    const int RevisionLength = 40;

    if (value.Length != RevisionLength)
    {
        return false;
    }

    foreach (var character in value)
    {
        if (!char.IsAsciiHexDigit(character))
        {
            return false;
        }
    }

    return true;
}

static bool HasOtherFiles(string folder, string executable)
{
    foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
    {
        if (file != executable)
        {
            return true;
        }
    }

    return false;
}

static async Task RunAsync(string command, string[] arguments, string root)
{
    var status = await Process.RunAsync(new ProcessStartInfo(command, arguments) { WorkingDirectory = root });
    if (status.ExitCode != 0)
    {
        throw new InvalidOperationException($"Computer-run preparation failed: {command} exited with {status.ExitCode}.");
    }
}

static async Task<string> ReadAsync(string command, string[] arguments, string root)
{
    var status = await Process.RunAndCaptureTextAsync(new ProcessStartInfo(command, arguments) { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true, });
    if (status.ExitStatus.ExitCode != 0)
    {
        throw new InvalidOperationException($"Computer-run source verification failed: {status.StandardError}");
    }

    return status.StandardOutput.Trim();
}
