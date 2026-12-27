// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Says how to get Hunspell on a Linux system, because AgentGrid brings no spell checker of its own.</summary>
internal static class HunspellAdvice
{
    /// <summary>The file in which a Linux system says what it is.</summary>
    internal const string SystemFile = "/etc/os-release";

    /// <summary>The language to use when the user's is not known. Its dictionary is there on every system.</summary>
    private const string Fallback = "en-US";

    /// <summary>Describes what is missing and how to install it.</summary>
    /// <param name="system">What the system says about itself.</param>
    /// <param name="language">The language of the user, such as en-GB, or an empty string.</param>
    /// <returns>The words with the command, when it is known for this system.</returns>
    internal static string Describe(string system, string language)
    {
        const string News = "The spell check of the prompt needs Hunspell and a dictionary, and this computer does not have them.";
        var command = FindCommand(system, language);
        return command.Length > 0
            ? $"{News} To install them, open a terminal and run: {command}"
            : $"{News} Install hunspell and the dictionary of your language with the package manager of this system.";
    }

    /// <summary>Finds the command for a system. Each one has its own names for the dictionaries.</summary>
    /// <param name="system">What the system says about itself.</param>
    /// <param name="language">The language of the user.</param>
    /// <returns>The command, or an empty string.</returns>
    private static string FindCommand(string system, string language)
    {
        var name = language.Contains('-', StringComparison.Ordinal) ? language : Fallback;
        foreach (var id in ReadNames(system))
        {
            if (CreateCommand(id, name, name.Split('-')[0]) is { Length: > 0 } command)
            {
                return command;
            }
        }

        return string.Empty;
    }

    /// <summary>Creates the command for a system.</summary>
    /// <param name="system">The name of the system.</param>
    /// <param name="name">The language with its country.</param>
    /// <param name="family">The language alone.</param>
    /// <returns>The command, or an empty string when AgentGrid does not know the system.</returns>
    private static string CreateCommand(string system, string name, string family) => system switch
    {
        "debian" or "ubuntu" => $"sudo apt install hunspell hunspell-{(family is "en" or "de" or "pt" ? name.ToLowerInvariant() : family)}",
        "fedora" or "rhel" => $"sudo dnf install hunspell hunspell-{(family == "en" ? name : family)}",
        "arch" => $"sudo pacman -S hunspell hunspell-{NameForArch(name, family)}",
        "suse" or "opensuse" => $"sudo zypper install hunspell myspell-{name.Replace('-', '_')}",
        _ => string.Empty,
    };

    /// <summary>Finds the end of the name that Arch Linux has for a dictionary.</summary>
    /// <param name="name">The language with its country.</param>
    /// <param name="family">The language alone.</param>
    /// <returns>The end of the name.</returns>
    private static string NameForArch(string name, string family) => family switch
    {
        "en" => name.ToLowerInvariant().Replace('-', '_'),
        "es" => "es_any",
        "fr" => "fr-classical",
        _ => family,
    };

    /// <summary>Reads the name of a system and the ones it is like.</summary>
    /// <param name="system">What the system says about itself.</param>
    /// <returns>The names, its own first.</returns>
    private static List<string> ReadNames(string system)
    {
        var names = new List<string>();
        foreach (var key in (ReadOnlySpan<string>)["ID=", "ID_LIKE="])
        {
            foreach (var line in system.Split('\n'))
            {
                if (line.StartsWith(key, StringComparison.Ordinal))
                {
                    names.AddRange(line[key.Length..].Trim().Trim('"', '\'').Split(' '));
                }
            }
        }

        return names;
    }
}
