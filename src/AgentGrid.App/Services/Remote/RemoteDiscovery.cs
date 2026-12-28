// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace AgentGrid.App.Services.Remote;

/// <summary>Discovers local WSL distributions and literal SSH configuration aliases.</summary>
internal static class RemoteDiscovery
{
    /// <summary>Maximum number of nested SSH configuration files.</summary>
    private const int MaxDepth = 8;

    /// <summary>Maximum number of SSH configuration files read in one scan.</summary>
    private const int MaxFiles = 256;

    /// <summary>Glob characters accepted in a file-name pattern.</summary>
    private static readonly SearchValues<char> GlobCharacters = SearchValues.Create("*?");

    /// <summary>Lists locally registered WSL distributions on Windows.</summary>
    /// <param name="token">Cancels the discovery process.</param>
    /// <returns>The registered distribution names, or an empty array if WSL is unavailable.</returns>
    internal static async Task<string[]> DistributionsAsync(CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        try
        {
            var start = new ProcessStartInfo("wsl.exe", ["--list", "--quiet"])
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.Unicode,
            };
            using var process = Process.Start(start);
            if (process is null)
            {
                return [];
            }

            await using var registration = token.UnsafeRegister(static state => Stop((Process)state!), process);
            var stdout = process.StandardOutput.ReadToEndAsync(token);
            var stderr = process.StandardError.ReadToEndAsync(token);
            var status = await process.WaitForExitStatusAsync(token).ConfigureAwait(false);
            var output = await stdout.ConfigureAwait(false);
            _ = await stderr.ConfigureAwait(false);
            if (status.ExitCode != 0)
            {
                return [];
            }

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (IsDistribution(name))
                {
                    _ = names.Add(name);
                }
            }

            return [.. names];
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or InvalidOperationException)
        {
            return [];
        }
    }

    /// <summary>Reads literal aliases from an SSH config and its included files.</summary>
    /// <param name="configFile">The SSH config file to scan.</param>
    /// <returns>Distinct aliases that can safely be passed as SSH destinations.</returns>
    internal static string[] Profiles(string configFile)
    {
        var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        ReadConfig(configFile, 0, visited, aliases);
        return [.. aliases.Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Checks that a literal SSH alias cannot be interpreted as an option or pattern.</summary>
    /// <param name="name">The alias.</param>
    /// <returns>Whether the alias is suitable for an SSH destination argument.</returns>
    internal static bool IsSafeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name[0] == '-')
        {
            return false;
        }

        foreach (var c in name)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks that a WSL name can be passed as one argument.</summary>
    /// <param name="name">The distribution name.</param>
    /// <returns>Whether the name is usable.</returns>
    internal static bool IsDistribution(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name[0] == '-' || name != name.Trim())
        {
            return false;
        }

        foreach (var c in name)
        {
            if (char.IsControl(c))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Stops the discovery process on cancellation.</summary>
    /// <param name="process">The process started by discovery.</param>
    private static void Stop(Process process)
    {
        try
        {
            process.Kill();
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            // The process may have already exited.
        }
    }

    /// <summary>Reads one config file while limiting cycles and resource use.</summary>
    /// <param name="path">The file to read.</param>
    /// <param name="depth">The nesting depth.</param>
    /// <param name="visited">Files already visited.</param>
    /// <param name="aliases">Collected aliases.</param>
    private static void ReadConfig(string path, int depth, HashSet<string> visited, HashSet<string> aliases)
    {
        if (depth > MaxDepth || visited.Count >= MaxFiles)
        {
            return;
        }

        try
        {
            path = Path.GetFullPath(path);
            if (!visited.Add(path) || !File.Exists(path))
            {
                return;
            }

            foreach (var line in File.ReadLines(path))
            {
                var words = Words(line);
                ReadWords(path, words, depth, visited, aliases);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // A missing or unreadable optional config does not prevent other files being scanned.
        }
    }

    /// <summary>Processes the aliases or includes in a configuration line.</summary>
    /// <param name="path">The containing configuration.</param>
    /// <param name="words">The parsed line.</param>
    /// <param name="depth">The nesting depth.</param>
    /// <param name="visited">Files already visited.</param>
    /// <param name="aliases">Collected aliases.</param>
    private static void ReadWords(string path, string[] words, int depth, HashSet<string> visited, HashSet<string> aliases)
    {
        if (words.Length < 2)
        {
            return;
        }

        var host = words[0].Equals("Host", StringComparison.OrdinalIgnoreCase);
        var include = words[0].Equals("Include", StringComparison.OrdinalIgnoreCase);
        for (var i = 1; i < words.Length; i++)
        {
            if (host && IsSafeName(words[i]))
            {
                _ = aliases.Add(words[i]);
            }
            else if (include)
            {
                ReadInclude(path, words[i], depth, visited, aliases);
            }
        }
    }

    /// <summary>Resolves a relative or home-relative include and optional file-name wildcard.</summary>
    /// <param name="parent">The containing configuration.</param>
    /// <param name="include">An included path.</param>
    /// <param name="depth">The nesting depth.</param>
    /// <param name="visited">Files already visited.</param>
    /// <param name="aliases">Collected aliases.</param>
    private static void ReadInclude(string parent, string include, int depth, HashSet<string> visited, HashSet<string> aliases)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        const int homePrefixLength = 2;
        var name = include.StartsWith("~/", StringComparison.Ordinal) ? Path.Combine(home, include[homePrefixLength..]) : include;
        var full = Path.GetFullPath(name, Path.GetDirectoryName(parent)!);
        if (full.AsSpan().IndexOfAny(GlobCharacters) < 0)
        {
            ReadConfig(full, depth + 1, visited, aliases);
            return;
        }

        var folder = Path.GetDirectoryName(full)!;
        if (folder.AsSpan().IndexOfAny(GlobCharacters) >= 0 || !Directory.Exists(folder))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(folder, Path.GetFileName(full)).Order(StringComparer.Ordinal))
        {
            if (visited.Count >= MaxFiles)
            {
                break;
            }

            ReadConfig(file, depth + 1, visited, aliases);
        }
    }

    /// <summary>Splits SSH configuration words while respecting quoted paths and comments.</summary>
    /// <param name="line">One configuration line.</param>
    /// <returns>The parsed words.</returns>
    private static string[] Words(string line)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var quote = '\0';
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quote == '\0' && c == '#')
            {
                break;
            }

            if (UpdateQuote(ref quote, c))
            {
                continue;
            }

            if (char.IsWhiteSpace(c) && quote == '\0')
            {
                FlushWord(words, word);
            }
            else
            {
                _ = word.Append(c);
            }
        }

        if (word.Length > 0 && quote == '\0')
        {
            FlushWord(words, word);
        }

        return [.. words];
    }

    /// <summary>Updates the active quote and reports whether it consumed the character.</summary>
    /// <param name="quote">The active quote, if any.</param>
    /// <param name="character">The current character.</param>
    /// <returns>Whether the quote consumed the character.</returns>
    private static bool UpdateQuote(ref char quote, char character)
    {
        if (character is not ('\'' or '"'))
        {
            return false;
        }

        if (quote == '\0')
        {
            quote = character;
            return true;
        }

        if (quote == character)
        {
            quote = '\0';
            return true;
        }

        return false;
    }

    /// <summary>Commits a parsed nonempty word.</summary>
    /// <param name="words">The accumulated words.</param>
    /// <param name="word">The current word.</param>
    private static void FlushWord(List<string> words, StringBuilder word)
    {
        if (word.Length == 0)
        {
            return;
        }

        words.Add(word.ToString());
        _ = word.Clear();
    }
}
