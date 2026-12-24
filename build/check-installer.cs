// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Installs, updates and removes AgentGrid on a build server: dotnet run build/check-installer.cs <older installer> <newer installer>
// It changes the computer, so it refuses to run anywhere else.
using System.Diagnostics;

const int InstallerParts = 2;

const int Attempts = 30;

const string Service = "AgentGridNode";

if (args.Length != InstallerParts || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
{
    await Console.Error.WriteLineAsync("This check installs AgentGrid for all users, so it only runs on a GitHub build server and needs two installers.");
    return 1;
}

var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AgentGrid");

var node = Path.Combine(folder, "agentgrid-node.exe");

await SetupAsync("/i", args[0]);

await RunAsync(node, "help");

await RunAsync(node, "install");

await RequireAsync("RUNNING", "The service does not run after its installation.");

await SetupAsync("/i", args[1]);

await RequireAsync("RUNNING", "The service does not run after the update.");

await SetupAsync("/x", args[1]);

await RequireAsync("1060", "The service is still there after AgentGrid was removed.");

if (File.Exists(node))
{
    throw new InvalidOperationException("The programs are still there after AgentGrid was removed.");
}

await Console.Out.WriteLineAsync("AgentGrid can be installed, updated and removed.");

return 0;

static Task SetupAsync(string action, string installer) => RunAsync("msiexec", action, Path.GetFullPath(installer), "/qn", "/norestart");

static async Task RunAsync(string program, params string[] arguments)
{
    await Console.Out.WriteLineAsync($"{program} {string.Join(' ', arguments)}");
    var status = await Process.RunAsync(program, arguments);
    if (status.ExitCode != 0)
    {
        throw new InvalidOperationException($"{program} ended with {status.ExitCode}.");
    }
}

static async Task RequireAsync(string state, string problem)
{
    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
    for (var attempt = 0; attempt < Attempts; attempt++)
    {
        var result = await Process.RunAndCaptureTextAsync("sc.exe", ["query", Service]);
        if (result.StandardOutput.Contains(state, StringComparison.Ordinal))
        {
            return;
        }

        _ = await timer.WaitForNextTickAsync();
    }

    throw new InvalidOperationException(problem);
}
