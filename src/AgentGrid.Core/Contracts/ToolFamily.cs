// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.Core.Contracts;

/// <summary>Finds the skills and MCP servers that belong together. The same one has another name for each agent: that of the plugin before it, or an ending that says it is a server.</summary>
internal static class ToolFamily
{
    /// <summary>What separates a plugin from its skill.</summary>
    private const char PluginMark = ':';

    /// <summary>A plugin that only collects the skills of a user.</summary>
    private const string Collection = "anthropic-skills";

    /// <summary>The start of a name that says nothing about the subject.</summary>
    private const string Prefix = "cp-";

    /// <summary>The endings that say what it is, the longest first.</summary>
    private static readonly string[] _endings = ["-mcp-server", "-server", "-mcp"];

    /// <summary>Gets the key that a family shares.</summary>
    /// <param name="name">The name of a skill or an MCP server.</param>
    /// <returns>The key.</returns>
    internal static string GetKey(string name)
    {
        var core = GetCore(name);
        return string.Create(Count(core), core, static (target, source) =>
        {
            var length = 0;
            foreach (var letter in source)
            {
                if (!IsPart(letter))
                {
                    continue;
                }

                target[length] = char.ToLowerInvariant(letter);
                length++;
            }
        });
    }

    /// <summary>Checks whether two names belong together. It is called for every skill of every node, so it makes no text.</summary>
    /// <param name="left">A name.</param>
    /// <param name="right">Another name.</param>
    /// <returns>Whether they do.</returns>
    internal static bool IsSame(string left, string right)
    {
        if (string.Equals(left, right, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var first = GetCore(left);
        var second = GetCore(right);
        while (true)
        {
            first = Skip(first);
            second = Skip(second);
            if (first.IsEmpty || second.IsEmpty)
            {
                return first.IsEmpty && second.IsEmpty;
            }

            if (char.ToLowerInvariant(first[0]) != char.ToLowerInvariant(second[0]))
            {
                return false;
            }

            first = first[1..];
            second = second[1..];
        }
    }

    /// <summary>Gets a name without what a plugin puts before it.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The short name, or all of it when it says something else than the plugin.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string GetShortName(string name) => GetSkill(name).ToString();

    /// <summary>Leaves one name of each family.</summary>
    /// <param name="names">The names.</param>
    /// <returns>The names that are left, in the same order.</returns>
    internal static string[] Distinct(string[] names)
    {
        var kept = new List<string>(names.Length);
        foreach (var name in names)
        {
            if (!kept.Exists(other => IsSame(other, name)))
            {
                kept.Add(name);
            }
        }

        return kept.Count == names.Length ? names : [.. kept];
    }

    /// <summary>Gets the part of a name that says what it is about.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The part.</returns>
    private static ReadOnlySpan<char> GetCore(string name)
    {
        var core = GetSkill(name);
        if (core.Length > Prefix.Length && core.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            core = core[Prefix.Length..];
        }

        foreach (var ending in _endings)
        {
            if (core.Length > ending.Length && core.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
            {
                return core[..^ending.Length];
            }
        }

        return core;
    }

    /// <summary>Gets the name of a skill when its plugin has the same one, or only collects skills. Two plugins can have different skills with one name.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The skill, or all of the name.</returns>
    private static ReadOnlySpan<char> GetSkill(string name)
    {
        var text = name.AsSpan().Trim();
        var end = text.LastIndexOf(PluginMark);
        if (end < 0)
        {
            return text;
        }

        var plugin = text[..end];
        var skill = text[(end + 1)..];
        return plugin.Equals(skill, StringComparison.OrdinalIgnoreCase) || plugin.Equals(Collection, StringComparison.OrdinalIgnoreCase) ? skill : text;
    }

    /// <summary>Skips what only separates words.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The rest.</returns>
    private static ReadOnlySpan<char> Skip(ReadOnlySpan<char> text)
    {
        while (!text.IsEmpty && !IsPart(text[0]))
        {
            text = text[1..];
        }

        return text;
    }

    /// <summary>Counts the letters of a key.</summary>
    /// <param name="text">The name.</param>
    /// <returns>The number.</returns>
    private static int Count(ReadOnlySpan<char> text)
    {
        var count = 0;
        foreach (var letter in text)
        {
            count += IsPart(letter) ? 1 : 0;
        }

        return count;
    }

    /// <summary>Checks whether a letter says something. Some write two words as one, and others put a line between them.</summary>
    /// <param name="letter">The letter.</param>
    /// <returns>Whether it does.</returns>
    private static bool IsPart(char letter) => letter is not ('-' or '_' or ' ' or '.');
}
