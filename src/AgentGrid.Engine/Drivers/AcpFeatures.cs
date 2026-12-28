// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Drivers;

/// <summary>Holds what an agent said about itself.</summary>
/// <param name="Version">Its version.</param>
/// <param name="SignInMethods">The ways to sign in.</param>
/// <param name="CanResume">Whether it can continue a conversation without repeating it.</param>
/// <param name="CanLoad">Whether it can continue a conversation and repeats it first.</param>
/// <param name="CanDelete">Whether it can delete a conversation.</param>
/// <param name="CanSeeImages">Whether a prompt can hold images.</param>
internal sealed record AcpFeatures(string Version, string[] SignInMethods, bool CanResume, bool CanLoad, bool CanDelete, bool CanSeeImages)
{
    /// <summary>Gets whether Streamable HTTP MCP servers are supported.</summary>
    internal bool CanUseHttpMcp { get; init; }

    /// <summary>Reads the answer to the first call.</summary>
    /// <param name="result">The answer.</param>
    /// <returns>The features.</returns>
    internal static AcpFeatures Read(JsonCursor result)
    {
        var capabilities = result["agentCapabilities"u8];
        var sessions = capabilities["sessionCapabilities"u8];
        return new(
            result["agentInfo"u8]["version"u8].GetString(),
            JsonLists.ReadStrings(result["authMethods"u8], JsonNames.Id),
            sessions["resume"u8].Exists,
            capabilities["loadSession"u8].Token == System.Text.Json.JsonTokenType.True,
            sessions["delete"u8].Exists,
            capabilities["promptCapabilities"u8]["image"u8].Token == System.Text.Json.JsonTokenType.True)
        {
            CanUseHttpMcp = capabilities["mcpCapabilities"u8]["http"u8].Token == System.Text.Json.JsonTokenType.True,
        };
    }
}
