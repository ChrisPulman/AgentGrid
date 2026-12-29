// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Teams;

const int RequiredArguments = 4;

const int CustomArguments = 6;

const int MaximumArguments = 7;

if (args.Length is < RequiredArguments or > MaximumArguments || args.Length == CustomArguments - 1)
{
    throw new ArgumentException("Usage: dotnet run --project build/teams -- <bot-app-id> <website> <privacy-url> <terms-url> [<color.png> <outline.png> [output.zip]]");
}

if (!Guid.TryParse(args[0], out var appId))
{
    throw new ArgumentException("Bot app ID must be an Entra application GUID.");
}

var bytes = args.Length >= CustomArguments
    ? TeamsPackage.Build(appId, args[1], args[2], args[3], File.ReadAllBytes(args[RequiredArguments]), File.ReadAllBytes(args[RequiredArguments + 1]))
    : TeamsPackage.Build(appId, args[1], args[2], args[3]);

var output = Path.GetFullPath(args.Length == MaximumArguments ? args[CustomArguments] : "artifacts/teams/AgentGrid.zip");

_ = Directory.CreateDirectory(Path.GetDirectoryName(output)!);

using var file = new FileStream(output, FileMode.CreateNew);

file.Write(bytes);
