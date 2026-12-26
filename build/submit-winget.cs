// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Sends the files from build/winget.cs to Microsoft as a pull request: dotnet run build/submit-winget.cs <version>
// It works as the account of GH_TOKEN, or of gh when that is not set. The release has to be public, because Microsoft's checks download it.
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;

const string Id = "ChrisPulman.AgentGrid";

const string Packages = "microsoft/winget-pkgs";

const string Manifests = "manifests/c/ChrisPulman/AgentGrid";

const string Project = "https://github.com/ChrisPulman/AgentGrid";

const string Send = "--method";

// WinGet accepts the files and has a remark. Older versions, such as the one of the build server, do that for the address of a newer schema.
const int Remark = unchecked((int)0x8A150028);

if (args is not [{ Length: > 0 } version])
{
    await Console.Error.WriteLineAsync("Write dotnet run build/submit-winget.cs <version>.");
    return 1;
}

var folder = Path.GetFullPath(Path.Combine(GetFolder(), "..", "artifacts", "winget", version));

var branch = $"{Id}-{version}";

var user = await ReadAsync("api", "user", "--jq", ".login");

// A request that was closed without a merge does not count, so the version can be sent again.
var filter = $""" .[] | select(.state != "CLOSED" and (.title | endswith("{Id} version {version}"))) | .url """;

var known = await ReadAsync("pr", "list", "--repo", Packages, "--search", $"{Id} in:title", "--state", "all", "--json", "url,state,title", "--jq", filter);

if (known.Length > 0)
{
    await Console.Out.WriteLineAsync($"Version {version} has already been sent: {known}");
    return 0;
}

var isValid = await ValidateAsync(folder);

var fork = $"{user}/winget-pkgs";

if (!await ExistsAsync($"repos/{fork}"))
{
    _ = await ReadAsync("repo", "fork", Packages, "--clone=false");
}

var title = $"{(await ExistsAsync($"repos/{Packages}/contents/{Manifests}") ? "New version" : "New package")}: {Id} version {version}";

var parent = await ReadAsync("api", $"repos/{Packages}/commits/master", "--jq", ".sha");

var parentTree = await ReadAsync("api", $"repos/{Packages}/commits/master", "--jq", ".commit.tree.sha");

var entries = new List<string>();

foreach (var file in Directory.GetFiles(folder, "*.yaml"))
{
    entries.AddRange(["-f", $"tree[][path]={Manifests}/{version}/{Path.GetFileName(file)}", "-f", "tree[][mode]=100644"]);
    entries.AddRange(["-f", "tree[][type]=blob", "-f", $"tree[][content]={await File.ReadAllTextAsync(file)}"]);
}

var tree = await ReadAsync(["api", Send, "POST", $"repos/{fork}/git/trees", "--jq", ".sha", "-f", $"base_tree={parentTree}", .. entries]);

// The address that GitHub gives every account keeps the real one private.
var address = await ReadAsync("api", "user", "--jq", """ "\(.id)+\(.login)@users.noreply.github.com" """);

var name = await ReadAsync("api", "user", "--jq", ".name // .login");

string[] author = ["-f", $"author[name]={name}", "-f", $"author[email]={address}"];

var commit = await ReadAsync(["api", Send, "POST", $"repos/{fork}/git/commits", "--jq", ".sha", "-f", $"message={title}", "-f", $"tree={tree}", "-f", $"parents[]={parent}", .. author]);

// The branch is there when a run before this one stopped in the middle.
var isStarted = await ExistsAsync($"repos/{fork}/git/ref/heads/{branch}");

_ = isStarted
    ? await ReadAsync("api", Send, "PATCH", $"repos/{fork}/git/refs/heads/{branch}", "-f", $"sha={commit}", "-F", "force=true")
    : await ReadAsync("api", Send, "POST", $"repos/{fork}/git/refs", "-f", $"ref=refs/heads/{branch}", "-f", $"sha={commit}");

var body = $"""
    ## 📖 Description

    AgentGrid {version}. AgentGrid runs coding agents such as Claude Code, OpenAI Codex and GitHub Copilot as one team, on this computer and on others.

    The MSI installers for x64 and Arm64 are signed and come from the [GitHub release]({Project}/releases/tag/v{version}).
    The release build installs, updates and removes the x64 installer on Windows. The manifest itself has not been installed with `winget install --manifest`.

    ## ✅ Checklist

    - [x] Signed the [Contributor License Agreement](https://cla.opensource.microsoft.com)
    - [ ] Linked to an issue (if applicable)

    ## 📦 Manifest Checklist

    - [x] Checked that there aren't other open [pull requests](https://github.com/{Packages}/pulls) for the same manifest update/change
    - [x] This PR only modifies one (1) manifest
    - [{(isValid ? 'x' : ' ')}] Validated manifest locally with `winget validate --manifest <path>`
    - [ ] Tested manifest locally with `winget install --manifest <path>`
    - [x] Manifest conforms to the [1.28 schema](https://github.com/{Packages}/tree/master/doc/manifest/schema/1.28.0)
    """;

await Console.Out.WriteLineAsync(await ReadAsync("pr", "create", "--repo", Packages, "--base", "master", "--head", $"{user}:{branch}", "--title", title, "--body", body));

return 0;

static async Task<bool> ValidateAsync(string folder)
{
    try
    {
        var status = await Process.RunAsync("winget", ["validate", "--manifest", folder, "--disable-interactivity"]);
        return status.ExitCode is 0 or Remark ? true : throw new InvalidOperationException("WinGet does not accept the files.");
    }
    catch (Win32Exception)
    {
        await Console.Out.WriteLineAsync("WinGet is not installed here, so only Microsoft's checks validate the files.");
        return false;
    }
}

static async Task<bool> ExistsAsync(string path) => (await Process.RunAndCaptureTextAsync("gh", ["api", path, "--silent"])).ExitStatus.ExitCode == 0;

static async Task<string> ReadAsync(params string[] arguments)
{
    var result = await Process.RunAndCaptureTextAsync("gh", arguments);
    return result.ExitStatus.ExitCode == 0
        ? result.StandardOutput.Trim()
        : throw new InvalidOperationException($"gh {arguments[0]} {arguments[1]} did not work. {result.StandardError.Trim()}");
}

static string GetFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
