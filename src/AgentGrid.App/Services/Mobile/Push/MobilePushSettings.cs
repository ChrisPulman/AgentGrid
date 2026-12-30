// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.App.Services.Mobile.Push;

/// <summary>Owner-provided push credentials, read only from local configuration.</summary>
internal sealed record MobilePushSettings
{
    /// <summary>Maximum identifier length.</summary>
    private const int IdentifierLimit = 255;

    /// <summary>Gets the Apple signing key path.</summary>
    internal string AppleKeyPath { get; init; } = string.Empty;

    /// <summary>Gets the Apple signing key identifier.</summary>
    internal string AppleKeyId { get; init; } = string.Empty;

    /// <summary>Gets the Apple team identifier.</summary>
    internal string AppleTeamId { get; init; } = string.Empty;

    /// <summary>Gets the application bundle identifier.</summary>
    internal string AppleTopic { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether Apple development delivery is selected.</summary>
    internal bool AppleSandbox { get; init; }

    /// <summary>Gets the Firebase service account path.</summary>
    internal string GoogleKeyPath { get; init; } = string.Empty;

    /// <summary>Gets a local setup hint without disclosing credentials or claiming delivery.</summary>
    internal string AppleSetup => Supports("ios")
        ? AppleEnvironment
        : "iOS · Check APNs key, team and topic";

    /// <summary>Gets the Firebase file presence without inspecting its contents.</summary>
    internal string AndroidSetup => Supports("android")
        ? "Android · Service account file found"
        : "Android · Set a Firebase service account file";

    /// <summary>Gets the selected Apple environment.</summary>
    private string AppleEnvironment => AppleSandbox ? "iOS · Sandbox settings found" : "iOS · Production settings found";

    /// <summary>Reads owner-provided environment configuration.</summary>
    /// <returns>The configuration.</returns>
    internal static MobilePushSettings FromEnvironment() => new()
    {
        AppleKeyPath = Read("AGENTGRID_APNS_KEY_PATH"),
        AppleKeyId = Read("AGENTGRID_APNS_KEY_ID"),
        AppleTeamId = Read("AGENTGRID_APNS_TEAM_ID"),
        AppleTopic = Read("AGENTGRID_APNS_TOPIC"),
        AppleSandbox = string.Equals(Read("AGENTGRID_APNS_SANDBOX"), "true", StringComparison.OrdinalIgnoreCase),
        GoogleKeyPath = Read("AGENTGRID_FCM_SERVICE_ACCOUNT_PATH"),
    };

    /// <summary>Reads a bounded local credential file.</summary>
    /// <param name="path">The absolute path.</param>
    /// <returns>The credential text.</returns>
    /// <exception cref="InvalidDataException">The local credential is invalid or too large.</exception>
    internal static string ReadCredential(string path)
    {
        if (!LocalFile(path) || new FileInfo(path).Length > 65_536)
        {
            throw new InvalidDataException("Push credential configuration is invalid.");
        }

        return File.ReadAllText(path);
    }

    /// <summary>Reads a required service-account string.</summary>
    /// <param name="root">The credential object.</param>
    /// <param name="name">The property name.</param>
    /// <returns>The bounded value.</returns>
    /// <exception cref="InvalidDataException">A required credential field is invalid.</exception>
    internal static string Required(JsonElement root, string name)
    {
        var value = root.GetProperty(name).GetString();
        if (string.IsNullOrWhiteSpace(value) || value.Length > 16_384)
        {
            throw new InvalidDataException("Push credential configuration is invalid.");
        }

        return value;
    }

    /// <summary>Checks whether a provider has complete configuration.</summary>
    /// <param name="platform">The platform.</param>
    /// <returns>Whether credentials are configured.</returns>
    internal bool Supports(string platform) => platform switch
    {
        "ios" => LocalFile(AppleKeyPath) && Identifier(AppleKeyId) && Identifier(AppleTeamId) && Identifier(AppleTopic),
        "android" or "android-fid" => LocalFile(GoogleKeyPath),
        _ => false,
    };

    /// <summary>Validates a local path without accepting network shares.</summary>
    /// <param name="path">The path.</param>
    /// <returns>Whether the file is local and present.</returns>
    private static bool LocalFile(string path) => Path.IsPathFullyQualified(path) && !path.StartsWith("\\\\", StringComparison.Ordinal) && File.Exists(path);

    /// <summary>Validates bounded identifiers used in provider headers.</summary>
    /// <param name="value">The identifier.</param>
    /// <returns>Whether only identifier characters are present.</returns>
    private static bool Identifier(string value)
    {
        if (value.Length is < 1 or > IdentifierLimit)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not '.' and not '-' and not '_')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Reads an optional environment value.</summary>
    /// <param name="name">The variable name.</param>
    /// <returns>The value.</returns>
    private static string Read(string name) => Environment.GetEnvironmentVariable(name) ?? string.Empty;
}
