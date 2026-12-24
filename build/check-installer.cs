// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Installs, updates and removes AgentGrid on a build server: dotnet run build/check-installer.cs <older installer> <newer installer>
// It also checks that the node runs for a user who has never signed in, as after a power cut.
// It changes the computer, so it refuses to run anywhere else.
using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Principal;

const int InstallerParts = 2;

const int Attempts = 30;

const int Port = 47_821;

const int SecretBytes = 5;

const string Service = "AgentGridNode";

const string Tool = "sc.exe";

const string Accounts = "net.exe";

const string Absent = "agridtest";

const string Firewall = "firewall";

if (!OperatingSystem.IsWindows() || args.Length != InstallerParts || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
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

await RequireNodeAsync("The node does not answer after its installation.");

// The rules stay with an update and go with AgentGrid.
await RunAsync(node, Firewall, "open", "public");

await RunAsync(node, Firewall);

await RequireRulesAsync(isPresent: true, "The firewall has no rule for AgentGrid.");

await SetupAsync("/i", args[1]);

await RequireRulesAsync(isPresent: true, "The update has removed the firewall's rules.");

await RequireAsync("RUNNING", "The service does not run after the update.");

await RequireNodeAsync("The node does not answer after the update.");

// Net only takes 14 characters.
await RunAsync(Accounts, "user", Absent, $"{Convert.ToHexString(RandomNumberGenerator.GetBytes(SecretBytes))}aA1!", "/add");

await RunAsync(Accounts, "localgroup", "Administrators", Absent, "/add");

await RunAsync(Tool, "stop", Service);

await RequireAsync("STOPPED", "The service does not stop.");

await RunAsync(Tool, "config", Service, "binPath=", $"\"{node}\" service {new NTAccount(Absent).Translate(typeof(SecurityIdentifier)).Value}");

await RunAsync(Tool, "start", Service);

await RequireNodeAsync("The node does not answer for a user who has not signed in.");

if (!Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "..", Absent, "AppData", "Local", "AgentGrid", "node")))
{
    throw new InvalidOperationException("The node does not use the folder of the user who has not signed in.");
}

await SetupAsync("/x", args[1]);

await RequireAsync("1060", "The service is still there after AgentGrid was removed.");

await RequireRulesAsync(isPresent: false, "The firewall's rules are still there after AgentGrid was removed.");

if (File.Exists(node))
{
    throw new InvalidOperationException("The programs are still there after AgentGrid was removed.");
}

await Console.Out.WriteLineAsync("AgentGrid can be installed, updated and removed.");

return 0;

static Task SetupAsync(string action, string installer) => RunAsync("msiexec", action, Path.GetFullPath(installer), "/qn", "/norestart");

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
