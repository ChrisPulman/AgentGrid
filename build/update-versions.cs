// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Builds the nodes for build/check-update.cs: dotnet run build/update-versions.cs <runtime identifier>
// They trust an authority that is made for this run, so nothing else ever accepts them. artifacts/update gets five of them: 0.9.1 is the old
// version and 0.9.2 the new one, 0.9.3 stops soon after its start, 0.9.0 is older than all, and somebody else has signed 0.9.4.
using System.Diagnostics;
using System.Runtime.CompilerServices;

const string Publisher = "AgentGrid Test";

const string Authority = "authority";

const string Stranger = "stranger";

const string Old = "0.9.1";

const string New = "0.9.2";

const string Broken = "0.9.3";

const string Older = "0.9.0";

const string Foreign = "0.9.4";

const string Tool = "dotnet";

const string Root = "root.cer";

const string Place = "await output.WriteLineAsync($\"The node is listening";

const string Defect = "await Task.FromException(new InvalidOperationException(\"This version stops again and again on purpose.\")).ConfigureAwait(false);";

const long BuildMemory = 4L << 30;

if (args is not [var runtime])
{
    await Console.Error.WriteLineAsync("Write dotnet run build/update-versions.cs <runtime identifier>.");
    return 1;
}

var root = Path.GetFullPath(Path.Combine(GetFolder(), ".."));

var work = Path.Combine(root, "artifacts", "update");

foreach (var name in (string[])[Authority, Stranger])
{
    await RunAsync(new(Tool, ["run", Path.Combine(GetFolder(), "test-certificate.cs"), Path.Combine(work, name), Publisher]));
}

await BreakAsync(root, Path.Combine(work, "source"));

string[] builds = [Old, New, Broken];

// A native build needs much memory, and Macs on GitHub have little.
var options = new ParallelOptions { MaxDegreeOfParallelism = (int)Math.Clamp(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / BuildMemory, 1, builds.Length) };

await Parallel.ForEachAsync(builds, options, async (version, _) => await PublishAsync(version));

// Nobody ever starts these two.
foreach (var version in (string[])[Older, Foreign])
{
    var target = Directory.CreateDirectory(Path.Combine(work, version, runtime)).FullName;
    foreach (var file in Directory.GetFiles(Path.Combine(work, Old, runtime), "agentgrid-node*"))
    {
        File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
    }
}

foreach (var version in (string[])[.. builds, Older, Foreign])
{
    var signer = Path.Combine(work, version == Foreign ? Stranger : Authority);
    var start = new ProcessStartInfo(Tool, ["run", Path.Combine(GetFolder(), "list-update.cs"), version, Path.Combine(work, version, runtime)]);
    start.Environment["SAFESIGN_PROVIDER"] = "file";
    start.Environment["SAFESIGN_CERT_FILE"] = Path.Combine(signer, "publisher.pfx");
    start.Environment["UPDATE_ROOT"] = Path.Combine(signer, Root);
    await RunAsync(start);
}

return 0;

Task PublishAsync(string version) => RunAsync(new(
    Tool,
    [
        "publish", Path.Combine(version == Broken ? Path.Combine(work, "source") : root, "src", "AgentGrid.Node"), "-c", "Release", "-r", runtime,
        "-o", Path.Combine(work, version, runtime), "--artifacts-path", Path.Combine(work, "build", version), "--nologo", "-v", "quiet",
        $"-p:Version={version}", $"-p:MinVerVersionOverride={version}", $"-p:UpdateRoot={Path.Combine(work, Authority, Root)}", $"-p:UpdatePublisher={Publisher}",
    ]));

// Copies the source and puts a mistake into the copy that shows only after the start, when the rehearsal is over.
static async Task BreakAsync(string root, string target)
{
    _ = Directory.CreateDirectory(target);
    foreach (var name in (string[])[".editorconfig", "Directory.Build.props", "Directory.Packages.props"])
    {
        File.Copy(Path.Combine(root, name), Path.Combine(target, name), overwrite: true);
    }

    foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*", SearchOption.AllDirectories))
    {
        var name = Path.GetRelativePath(root, file);
        if (Array.Exists(name.Split(Path.DirectorySeparatorChar), static part => part is "bin" or "obj"))
        {
            continue;
        }

        var copy = Path.Combine(target, name);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        File.Copy(file, copy, overwrite: true);
    }

    var runner = Path.Combine(target, "src", "AgentGrid.Node", "NodeRunner.cs");
    var source = await File.ReadAllTextAsync(runner);
    if (!source.Contains(Place, StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"{runner} has changed. Choose another place for the mistake.");
    }

    await File.WriteAllTextAsync(runner, source.Replace(Place, $"{Defect}\n        {Place}", StringComparison.Ordinal));
}

static async Task RunAsync(ProcessStartInfo start)
{
    await Console.Out.WriteLineAsync($"{start.FileName} {string.Join(' ', start.ArgumentList)}");
    var status = await Process.RunAsync(start);
    if (status.ExitCode != 0)
    {
        throw new InvalidOperationException($"{start.FileName} ended with {status.ExitCode}.");
    }
}

static string GetFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
