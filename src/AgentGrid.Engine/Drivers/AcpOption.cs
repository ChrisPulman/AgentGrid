// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.Engine.Drivers;

/// <summary>Describes a setting of a session, such as its model.</summary>
/// <param name="Method">The call that changes it.</param>
/// <param name="Id">The agent's name for it.</param>
/// <param name="Category">What it is about.</param>
/// <param name="Current">The value in use.</param>
/// <param name="Choices">The values it can have.</param>
internal sealed record AcpOption(string Method, string Id, string Category, string Current, AcpChoice[] Choices)
{
    /// <summary>The call that changes an option.</summary>
    public const string SetOption = "session/set_config_option";

    /// <summary>The older call that changes the model.</summary>
    public const string SetModel = "session/set_model";

    /// <summary>The older call that changes the mode.</summary>
    public const string SetMode = "session/set_mode";

    /// <summary>Checks whether the option has a value.</summary>
    /// <param name="value">The value.</param>
    /// <returns>Whether it can be chosen.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool Has(string value) => Array.Exists(Choices, choice => choice.Value == value);

    /// <summary>Finds the first of some names. Some agents write a mode as an address that ends with its name.</summary>
    /// <param name="names">The names.</param>
    /// <returns>The value, or null when there is none of them.</returns>
    internal string? FindNamed(ReadOnlySpan<string> names)
    {
        foreach (var name in names)
        {
            if (Array.Find(Choices, choice => IsNamed(choice.Value, name)) is { } choice)
            {
                return choice.Value;
            }
        }

        return null;
    }

    /// <summary>Checks whether the value in use has one of some names.</summary>
    /// <param name="names">The names.</param>
    /// <returns>Whether it has.</returns>
    internal bool IsOneOf(ReadOnlySpan<string> names)
    {
        foreach (var name in names)
        {
            if (IsNamed(Current, name))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Compares a value with a name.</summary>
    /// <param name="value">The value.</param>
    /// <param name="name">The name.</param>
    /// <returns>Whether they match.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsNamed(string value, string name) =>
        value.AsSpan(value.LastIndexOf('#') + 1).Equals(name, StringComparison.OrdinalIgnoreCase);
}
