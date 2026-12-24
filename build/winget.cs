// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Writes the files that describe a release to WinGet: dotnet run build/winget.cs <version>
// It reads the installers in artifacts/release, so run it after they are signed.
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

const string Id = "ChrisPulman.AgentGrid";

const string Schema = "1.10.0";

const string Project = "https://github.com/ChrisPulman/AgentGrid";

if (args is not [{ Length: > 0 } version])
{
    await Console.Error.WriteLineAsync("Write dotnet run build/winget.cs <version>.");
    return 1;
}

var artifacts = Path.GetFullPath(Path.Combine(GetFolder(), "..", "artifacts"));

var target = Path.Combine(artifacts, "winget", version);

_ = Directory.CreateDirectory(target);

var installers = new StringBuilder();

foreach (var platform in (string[])["x64", "arm64"])
{
    var name = $"AgentGrid-{version}-{platform}.msi";
    await using var installer = File.OpenRead(Path.Combine(artifacts, "release", name));
    _ = installers.Append($"""
        - Architecture: {platform}
          InstallerUrl: {Project}/releases/download/v{version}/{name}
          InstallerSha256: {Convert.ToHexString(await SHA256.HashDataAsync(installer))}

        """);
}

await WriteAsync("version", string.Empty, $"""
    PackageIdentifier: {Id}
    PackageVersion: {version}
    DefaultLocale: en-US
    ManifestType: version
    ManifestVersion: {Schema}

    """);

await WriteAsync("installer", ".installer", $"""
    PackageIdentifier: {Id}
    PackageVersion: {version}
    InstallerType: wix
    Scope: machine
    MinimumOSVersion: 10.0.17763.0
    InstallModes:
    - interactive
    - silent
    - silentWithProgress
    UpgradeBehavior: install
    Commands:
    - agentgrid-node
    ReleaseDate: {DateTime.UtcNow:yyyy-MM-dd}
    AppsAndFeaturesEntries:
    - DisplayName: AgentGrid
      Publisher: Chris Pulman
      UpgradeCode: '{"{0ADF4556-C71E-4C43-8A10-1F494F4CBC30}"}'
    Installers:
    {installers}ManifestType: installer
    ManifestVersion: {Schema}

    """);

await WriteAsync("defaultLocale", ".locale.en-US", $"""
    PackageIdentifier: {Id}
    PackageVersion: {version}
    PackageLocale: en-US
    Publisher: Chris Pulman
    PublisherUrl: https://github.com/ChrisPulman
    PublisherSupportUrl: {Project}/issues
    Author: Chris Pulman
    PackageName: AgentGrid
    PackageUrl: {Project}
    License: MIT
    LicenseUrl: {Project}/blob/main/LICENSE
    Copyright: Copyright (c) Chris Pulman and contributors
    ShortDescription: Runs coding agents such as Claude Code, OpenAI Codex and GitHub Copilot as one team, on this computer and on others.
    Moniker: agentgrid
    Tags:
    - agents
    - ai
    - claude
    - codex
    - copilot
    - developer-tools
    ReleaseNotesUrl: {Project}/releases/tag/v{version}
    ManifestType: defaultLocale
    ManifestVersion: {Schema}

    """);

await Console.Out.WriteLineAsync(target);

return 0;

Task WriteAsync(string type, string suffix, string content) => File.WriteAllTextAsync(
    Path.Combine(target, $"{Id}{suffix}.yaml"),
    $"# yaml-language-server: $schema=https://aka.ms/winget-manifest.{type}.{Schema}.schema.json\n\n{content.ReplaceLineEndings("\n")}");

static string GetFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
