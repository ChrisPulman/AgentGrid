// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;

namespace AgentGrid.Engine.Drivers;

/// <summary>Checks values from a master before they reach a command line.</summary>
internal static class ArgumentGuard
{
    /// <summary>The longest identifier to accept.</summary>
    private const int MaxLength = 128;

    /// <summary>The characters that model, effort and conversation identifiers use.</summary>
    private static readonly SearchValues<char> _allowed =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_.:/[]@");

    /// <summary>Checks an identifier.</summary>
    /// <param name="value">The identifier, which may be empty.</param>
    /// <returns>Whether it is safe to pass on.</returns>
    internal static bool IsSafe(string value) =>
        value.Length == 0 || (value.Length <= MaxLength && value[0] != '-' && !value.AsSpan().ContainsAnyExcept(_allowed));
}
