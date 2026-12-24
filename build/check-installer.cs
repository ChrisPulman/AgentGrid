// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Installs, updates and removes AgentGrid on a build server:
// dotnet run build/check-installer.cs <older installer> <newer installer> <folder with the programs of the newer one>
// It also checks that the node runs for a user who has never signed in, as after a power cut, and that an installer replaces
// the programs a master has brought in the meantime.
// It changes the computer, so it refuses to run anywhere else.
using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Principal;

const int Parts = 3;

const int ProgramsPart = 2;

const int Attempts = 30;

const int Port = 47_821;

const int SecretBytes = 5;

const string Service = "AgentGridNode";

const string Running = "RUNNING";

const string Tool = "sc.exe";

const string Accounts = "net.exe";

const string Absent = "agridtest";

const string Firewall = "firewall";

if (!OperatingSystem.IsWindows() || args.Length != Parts || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
{
    await Console.Error.WriteLineAsync("This check installs AgentGrid for all users, so it only runs on a GitHub build server and needs two installers and the programs.");
    return 1;
}

var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AgentGrid");

var node = Path.Combine(folder, "agentgrid-node.exe");

await SetupAsync("/i", args[0]);

await RunAsync(node, "help");

await RunAsync(node, "install");

await RequireAsync(Running, "The service does not run after its installation.");

await RequireNodeAsync("The node does not answer after its installation.");

// The rules stay with an update and go with AgentGrid.
await RunAsync(node, Firewall, "open", "public");

await RunAsync(node, Firewall);

await RequireRulesAsync(isPresent: true, "The firewall has no rule for AgentGrid.");

await StopAsync();

await ReplaceProgramsAsync(folder, node);

await RunAsync(Tool, "start", Service);

await RequireAsync(Running, "The service does not run with programs from a master.");

await SetupAsync("/i", args[1]);

foreach (var file in Array.FindAll(Directory.GetFiles(args[ProgramsPart]), static file => Path.GetExtension(file) is not (".pdb" or ".dbg")))
{
    var expected = await File.ReadAllBytesAsync(file);
    var installed = await File.ReadAllBytesAsync(Path.Combine(folder, Path.GetFileName(file)));
    if (!installed.AsSpan().SequenceEqual(expected))
    {
        throw new InvalidOperationException($"The installer has not replaced {Path.GetFileName(file)}.");
    }
}

await RequireRulesAsync(isPresent: true, "The update has removed the firewall's rules.");

await RequireAsync(Running, "The service does not run after the update.");

await RequireNodeAsync("The node does not answer after the update.");

// Net only takes 14 characters.
await RunAsync(Accounts, "user", Absent, $"{Convert.ToHexString(RandomNumberGenerator.GetBytes(SecretBytes))}aA1!", "/add");

await RunAsync(Accounts, "localgroup", "Administrators", Absent, "/add");

await StopAsync();

await RunAsync(Tool, "config", Service, "binPath=", $"\"{node}\" service {new NTAccount(Absent).Translate(typeof(SecurityIdentifier)).Value}");

await RunAsync(Tool, "start", Service);

await RequireNodeAsync("The node does not answer for a user who has not signed in.");

if (!Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "..", Absent, "AppData", "Local", "AgentGrid", "node")))
{
    throw new InvalidOperationException("The node does not use the folder of the user who has not signed in.");
}

// A master's update keeps the old programs for a while and may add a library.
var previous = Directory.CreateDirectory(Path.Combine(folder, "agentgrid-update", "previous-1")).FullName;

File.Copy(node, Path.Combine(previous, "agentgrid-node.exe"));

File.Copy(Path.Combine(folder, "libSkiaSharp.dll"), Path.Combine(folder, "libAdded.dll"));

await SetupAsync("/x", args[1]);

await RequireAsync("1060", "The service is still there after AgentGrid was removed.");

await RequireRulesAsync(isPresent: false, "The firewall's rules are still there after AgentGrid was removed.");

if (Directory.Exists(folder))
{
    throw new InvalidOperationException($"After AgentGrid was removed, these files are still there: {string.Join(", ", Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories))}");
}

await Console.Out.WriteLineAsync("AgentGrid can be installed, updated and removed.");

return 0;

static Task SetupAsync(string action, string installer) => RunAsync("msiexec", action, Path.GetFullPath(installer), "/qn", "/norestart");

static async Task ReplaceProgramsAsync(string folder, string node)
{
    // Windows Installer keeps a file with a higher version and one that was changed after it was installed, unless a package says otherwise.
    var newer = Path.Combine(Environment.SystemDirectory, "kernel32.dll");
    foreach (var file in Array.FindAll(Directory.GetFiles(folder), file => file != node && Path.GetExtension(file) is ".exe" or ".dll"))
    {
        File.Copy(newer, file, overwrite: true);
    }

    await File.AppendAllTextAsync(Path.Combine(folder, "agentgrid.update"), "newer");

    // The service has said goodbye, but its program may need another moment to end.
    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
    for (var attempt = 0; attempt < Attempts; attempt++)
    {
        try
        {
            await File.AppendAllTextAsync(node, "newer");
            return;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _ = await timer.WaitForNextTickAsync();
        }
    }

    throw new InvalidOperationException("The node's program cannot be replaced.");
}

static async Task StopAsync()
{
    await RunAsync(Tool, "stop", Service);
    await RequireAsync("STOPPED", "The service does not stop.");
}

static async Task RunAsync(string program, params string[] arguments)
{
    await Console.Out.WriteLineAsync($"{program} {arguments[0]}");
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
        var result = await Process.RunAndCaptureTextAsync(Tool, ["query", Service]);
        if (result.StandardOutput.Contains(state, StringComparison.Ordinal))
        {
            return;
        }

        _ = await timer.WaitForNextTickAsync();
    }

    throw new InvalidOperationException(problem);
}

static async Task RequireRulesAsync(bool isPresent, string problem)
{
    var status = await Process.RunAsync("netsh", ["advfirewall", Firewall, "show", "rule", "name=AgentGrid Node"]);
    if (status.ExitCode == 0 != isPresent)
    {
        throw new InvalidOperationException(problem);
    }
}

static async Task RequireNodeAsync(string problem)
{
    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
    for (var attempt = 0; attempt < Attempts; attempt++)
    {
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync("127.0.0.1", Port);
            return;
        }
        catch (SocketException)
        {
            _ = await timer.WaitForNextTickAsync();
        }
    }

    await RunAsync("wevtutil", "qe", "Application", "/q:*[System[Provider[@Name='AgentGridNode']]]", "/f:text", "/c:10", "/rd:true");
    throw new InvalidOperationException(problem);
}
