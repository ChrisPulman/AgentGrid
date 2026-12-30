// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Publishes the native programs for this system: dotnet run build/publish.cs [runtime identifier]
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

var runtime = args.Length > 0 ? args[0] : RuntimeInformation.RuntimeIdentifier;

var root = Path.GetFullPath(Path.Combine(GetFolder(), ".."));

var output = Path.Combine(root, "artifacts", runtime);

foreach (var project in (string[])["AgentGrid.Node", "AgentGrid.App"])
{
    string[] arguments = ["publish", Path.Combine(root, "src", project), "-c", "Release", "-r", runtime, "-o", output, "--nologo"];
    var status = await Process.RunAsync("dotnet", arguments);
    if (status.ExitCode != 0)
    {
        return status.ExitCode;
    }
}

var audioLibrary = runtime switch
{
    "win-x64" or "win-arm64" => "SDL3.dll",
    "linux-x64" or "linux-arm64" => "libSDL3.so",
    "osx-x64" or "osx-arm64" => "libSDL3.dylib",
    _ => null,
};

if (audioLibrary is not null && !File.Exists(Path.Combine(output, audioLibrary)))
{
    await Console.Error.WriteLineAsync($"{audioLibrary} is missing from the {runtime} publish output.");
    return 1;
}

foreach (var file in new DirectoryInfo(output).EnumerateFiles())
{
    await Console.Out.WriteLineAsync($"{file.Length >> 10} KiB  {file.FullName}");
}

return 0;

static string GetFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
