// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Proves on a build server that a master can update a node: dotnet run build/check-update.cs <runtime identifier>
// build/update-versions.cs has to run first. A master pairs with the old node, which runs as a service wherever this system allows that,
// and sends it the new version and the broken one. It changes the computer, so it refuses to run anywhere else.
#:project ../src/AgentGrid.Engine/AgentGrid.Engine.csproj
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AgentGrid.Core;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Core.Updates;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Settings;
using AgentGrid.Engine.Updates;
using ReactiveUI.Primitives;

const string Publisher = "AgentGrid Test";

const string Old = "0.9.1";

const string New = "0.9.2";

const string Broken = "0.9.3";

const string Older = "0.9.0";

const string Foreign = "0.9.4";

const string Loopback = "127.0.0.1";

const int Minute = 60;

const int StartMinutes = 1;

const int UpdateMinutes = 5;

const int ReturnMinutes = 10;

const int PauseSeconds = 5;

if (args is not [var runtime] || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
{
    await Console.Error.WriteLineAsync("This check installs a node and replaces it, so it only runs on a GitHub build server and needs a runtime identifier.");
    return 1;
}

var work = Path.GetFullPath(Path.Combine(GetFolder(), "..", "artifacts", "update"));

// Windows copies the program of the service to a folder of its own. The other systems run it where it is.
var place = Directory.CreateDirectory(Path.Combine(work, "installed")).FullName;

foreach (var file in (string[])[ProgramFolder.NodeName, UpdatePackage.FileName])
{
    File.Copy(Path.Combine(work, Old, runtime, file), Path.Combine(place, file), overwrite: true);
}

var node = Path.Combine(place, ProgramFolder.NodeName);

var isService = (await Process.RunAsync(node, ["install"])).ExitCode == 0;

Require(isService || !OperatingSystem.IsWindows(), "The service cannot be installed.");

await Console.Out.WriteLineAsync(isService ? "The node runs as a service." : "The node cannot be a service here, so this check starts it again whenever it stops.");

using var stop = new CancellationTokenSource();

var watching = isService ? Task.CompletedTask : WatchAsync(node, stop.Token);

var installed = OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AgentGrid") : place;

var records = Path.Combine(installed, ProgramFolder.WorkName);

var journal = Path.Combine(records, "journal.json");

var settings = new NodeStore(AgentGridPaths.Node).SettingsPath;

NodeIdentity? identity = null;

var state = LinkState.Offline;

try
{
    Require((await Process.RunAsync(node, ["limit", "agents", "3"])).ExitCode == 0, "The settings of the node cannot be changed.");
    await using var link = new NodeLink(await PairAsync(node), new RunRouter(static _ => { }, static (_, _, _) => { }), TimeProvider.System);
    using var identities = link.Identity.Subscribe(value => identity = value);
    using var updates = link.Update.Subscribe(static value => _ = Console.Out.WriteLineAsync($"{DateTime.UtcNow:T} update {value.State} {value.Version} {value.Problem}"));
    using var states = link.Link.Subscribe(value =>
    {
        state = value.State;
        _ = Console.Out.WriteLineAsync($"{DateTime.UtcNow:T} link {value.State} {identity?.Version} {value.Reason}");
    });
    link.Start();
    await WaitAsync(() => IsRunning(Old), StartMinutes, "The old version does not answer.");
    var before = (identity!.Id, Settings: await File.ReadAllTextAsync(settings));
    await RefuseAsync(link);
    await UpdateAsync(link);
    await RequireNewAsync(before.Id, before.Settings);
    await ReturnAsync(link);
    await RequireNewAsync(before.Id, before.Settings);
    var status = await SendAsync(link, Broken, UpdateWish.Retry);
    Require(status.State is UpdateState.Receiving or UpdateState.Checking, $"The node does not try the broken version again when somebody asks for it: {status}");
}
finally
{
    await StopAsync();
}

await Console.Out.WriteLineAsync("A master can update a node, and a node takes a broken version back by itself.");

return 0;

bool IsRunning(string version) => state == LinkState.Online && identity is not null && ProgramVersion.Shorten(identity.Version) == version;

// A list that a stranger has signed and an older version change nothing.
async Task RefuseAsync(NodeLink link)
{
    var answer = string.Empty;
    try
    {
        answer = $"{await SendAsync(link, Foreign, UpdateWish.None)}";
    }
    catch (InvalidOperationException exception)
    {
        answer = exception.Message;
    }

    Require(answer.Contains("not signed", StringComparison.Ordinal), $"The node gives another answer to a version that a stranger has signed: {answer}");
    var status = await SendAsync(link, Older, UpdateWish.None);
    Require(status.State == UpdateState.None, $"The node wants an older version: {status}");
}

async Task UpdateAsync(NodeLink link)
{
    _ = await SendAsync(link, New, UpdateWish.None);
    await WaitAsync(() => IsRunning(New), UpdateMinutes, "The new version does not answer.");
    await WaitAsync(() => !File.Exists(journal), UpdateMinutes, "The new version was not kept.");
}

async Task ReturnAsync(NodeLink link)
{
    var status = await SendAsync(link, Broken, UpdateWish.None);
    Require(status.State is UpdateState.Receiving or UpdateState.Checking, $"The node does not take the broken version: {status}");

    // The version before is back when the node runs it again and says what was wrong with the broken one.
    var startedAt = TimeProvider.System.GetTimestamp();
    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(PauseSeconds));
    while (status.State != UpdateState.Failed)
    {
        Require(TimeProvider.System.GetElapsedTime(startedAt).TotalMinutes < ReturnMinutes, $"The node does not come back from the broken version: {status}");
        _ = await timer.WaitForNextTickAsync();
        status = IsRunning(New) ? await OfferAsync(link) : status;
    }

    Require(status.Problem.Contains("broken on purpose", StringComparison.Ordinal), $"The broken version has failed for another reason: {status}");
}

async Task RequireNewAsync(Guid id, string content)
{
    Require(IsRunning(New) && !File.Exists(journal), $"The node runs version {identity?.Version}, or its update is not finished.");
    Require(identity!.Id == id && await File.ReadAllTextAsync(settings) == content, "The update has changed the settings of the node.");
    var isNew = Secrets.AreEqual(await HashAsync(Path.Combine(installed, ProgramFolder.NodeName)), await HashAsync(Path.Combine(work, New, runtime, ProgramFolder.NodeName)));
    Require(isNew, "The installed program is not the one of the new version.");
}

async Task<UpdateStatus> OfferAsync(NodeLink link)
{
    try
    {
        return await UpdateSender.OfferAsync(link, new(UpdateWish.None, (await ReadAsync(Broken)).Content), CancellationToken.None);
    }
    catch (IOException exception)
    {
        // The node has just stopped for the broken version, or because of it.
        return new(UpdateState.None, string.Empty, exception.Message, []);
    }
}

async Task<UpdateStatus> SendAsync(NodeLink link, string version, UpdateWish wish)
{
    var package = await ReadAsync(version);
    return await UpdateSender.SendAsync(
        link,
        new(wish, package.Content),
        package,
        (file, _) => Task.FromResult<Stream>(File.OpenRead(Path.Combine(work, version, runtime, file.Name))),
        static (_, _) => { },
        CancellationToken.None);
}

async Task<UpdatePackage> ReadAsync(string version)
{
    using var root = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(work, version == Foreign ? "stranger" : "authority", "root.cer"));
    return UpdatePackage.Read(await File.ReadAllBytesAsync(Path.Combine(work, version, runtime, UpdatePackage.FileName)), new(root, Publisher));
}

async Task StopAsync()
{
    foreach (var record in Directory.Exists(records) ? Directory.GetFiles(records, "*.json") : [])
    {
        await Console.Out.WriteLineAsync($"{Path.GetFileName(record)}: {await File.ReadAllTextAsync(record)}");
    }

    if (isService && OperatingSystem.IsWindows())
    {
        _ = await Process.RunAsync("wevtutil", ["qe", "Application", "/q:*[System[Provider[@Name='AgentGridNode']]]", "/f:text", "/c:20", "/rd:true"]);
    }

    if (isService && OperatingSystem.IsLinux())
    {
        _ = await Process.RunAsync("journalctl", ["--user", "--unit", "agentgrid-node", "--lines", "100", "--no-pager"]);
    }

    if (isService)
    {
        _ = await Process.RunAsync(node, ["uninstall"]);
    }

    await stop.CancelAsync();
    await watching;
}

// The node may still be starting. Its code works once, so an attempt that does not reach it uses nothing up.
static async Task<NodeEndpoint> PairAsync(string node)
{
    var output = (await Process.RunAndCaptureTextAsync(node, ["pair", Loopback])).StandardOutput;
    Require(PairingTicket.TryParse(Array.Find(output.Split('\n'), static line => PairingTicket.TryParse(line, out _)), out var ticket), $"The node gives no code: {output}");
    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
    for (var attempt = 1; true; attempt++)
    {
        try
        {
            var (acceptance, _) = await NodeConnector.PairAsync(ticket, CancellationToken.None);
            return new(ticket.Hosts, ticket.Port, ticket.Fingerprint, acceptance.Token);
        }
        catch (Exception exception) when (attempt < Minute && exception is IOException or SocketException)
        {
            _ = await timer.WaitForNextTickAsync();
        }
    }
}

// Does what a service manager does.
static async Task WatchAsync(string program, CancellationToken cancellationToken)
{
    while (!cancellationToken.IsCancellationRequested)
    {
        using var process = Process.Start(program, ["run"]);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            return;
        }

        await Console.Out.WriteLineAsync("The node has stopped. It is started again.".AsMemory(), CancellationToken.None);
        await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }
}

static async Task WaitAsync(Func<bool> isDone, int minutes, string problem)
{
    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
    for (var seconds = 0; !isDone(); seconds++)
    {
        Require(seconds < minutes * Minute, problem);
        _ = await timer.WaitForNextTickAsync();
    }
}

static async Task<string> HashAsync(string path)
{
    await using var stream = File.OpenRead(path);
    return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream));
}

static void Require([DoesNotReturnIf(false)] bool isTrue, string problem)
{
    if (!isTrue)
    {
        throw new InvalidOperationException(problem);
    }
}

static string GetFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
