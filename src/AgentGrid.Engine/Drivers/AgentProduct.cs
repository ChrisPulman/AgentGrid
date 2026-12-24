// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Describes how to use an agent product that speaks the Agent Client Protocol.</summary>
/// <param name="Kind">The product.</param>
/// <param name="Command">The program's name without a file ending.</param>
/// <param name="Arguments">What makes the program serve the protocol and ask before it acts.</param>
/// <param name="SignIn">The command that signs in, for a terminal.</param>
internal sealed record AgentProduct(AgentKind Kind, string Command, ImmutableArray<string> Arguments, string SignIn)
{
    /// <summary>Gets the variable that gives an account a settings folder of its own, or an empty string when there is none.</summary>
    public string HomeVariable { get; init; } = string.Empty;

    /// <summary>Gets the argument that names the settings folder as well, or an empty string when the variable is enough.</summary>
    public string HomeArgument { get; init; } = string.Empty;

    /// <summary>Gets variables for the agent's process. They are not saved anywhere, so the agent's own settings stay as they are.</summary>
    public ImmutableArray<(string Name, string Value)> Environment { get; init; } = [];

    /// <summary>Gets the ways to use a saved sign-in, best first. It is empty for a product that needs no such step.</summary>
    public ImmutableArray<string> SignInMethods { get; init; } = [];

    /// <summary>Gets the file that lists the MCP servers, relative to the settings folder. It is empty when it is not known.</summary>
    public string ServersFile { get; init; } = string.Empty;

    /// <summary>Gets the usual settings folder, relative to the user's folder.</summary>
    public string Home { get; init; } = string.Empty;
}
