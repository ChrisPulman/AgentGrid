// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Finds the spell checker of the operating system. So the user has the same languages as in other programs, and AgentGrid brings no word lists.</summary>
internal static class SystemSpelling
{
    /// <summary>Finds the spell checker.</summary>
    /// <returns>The spell checker, or <see langword="null"/> when this system has none.</returns>
    internal static ISpellingSource? Find()
    {
        if (OperatingSystem.IsWindows())
        {
            return WindowsSpelling.TryCreate();
        }

        return OperatingSystem.IsMacOS() ? MacSpelling.TryCreate() : HunspellSpelling.TryCreate(HunspellSpelling.Folders, ReadLanguage());
    }

    /// <summary>Says how to get a spell checker. Windows and macOS always have one.</summary>
    /// <returns>The words, or an empty string when there is nothing to install.</returns>
    internal static string Explain()
    {
        if (!OperatingSystem.IsLinux())
        {
            return string.Empty;
        }

        var system = File.Exists(HunspellAdvice.SystemFile) ? File.ReadAllText(HunspellAdvice.SystemFile) : string.Empty;
        return HunspellAdvice.Describe(system, ReadLanguage());
    }

    /// <summary>Reads the language of the user on Linux.</summary>
    /// <returns>The language, such as en-GB, or an empty string.</returns>
    private static string ReadLanguage()
    {
        foreach (var name in (ReadOnlySpan<string>)["LC_ALL", "LC_MESSAGES", "LANG"])
        {
            if (Environment.GetEnvironmentVariable(name) is { Length: > 1 } value)
            {
                return value.Split('.', '@')[0].Replace('_', '-');
            }
        }

        return string.Empty;
    }
}
