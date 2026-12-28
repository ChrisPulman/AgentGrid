// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using AgentGrid.Core.Wire;

namespace AgentGrid.Node;

/// <summary>A validated terminal command without credentials or side effects.</summary>
/// <param name="Action">The CLI operation.</param>
/// <param name="Request">The corresponding host operation.</param>
internal sealed record TerminalOptions(string Action, TerminalRequest Request)
{
    /// <summary>The local approval operation.</summary>
    internal const string Allow = "allow";

    /// <summary>The local revocation operation.</summary>
    internal const string Revoke = "revoke";

    /// <summary>The create operation.</summary>
    internal const string Create = "create";

    /// <summary>The read operation.</summary>
    internal const string Read = "read";

    /// <summary>The input operation.</summary>
    internal const string Send = "send";

    /// <summary>The wait operation.</summary>
    internal const string Wait = "wait";

    /// <summary>The resize operation.</summary>
    internal const string Resize = "resize";

    /// <summary>The close operation.</summary>
    internal const string Close = "close";

    /// <summary>The command word count of an option pair.</summary>
    private const int PairWords = 2;

    /// <summary>The session identity option.</summary>
    private const string IdOption = "--id";

    /// <summary>The exact authorized directory option.</summary>
    private const string DirectoryOption = "--directory";

    /// <summary>The shell option.</summary>
    private const string ShellOption = "--shell";

    /// <summary>The width option.</summary>
    private const string ColumnsOption = "--columns";

    /// <summary>The height option.</summary>
    private const string RowsOption = "--rows";

    /// <summary>The output cursor option.</summary>
    private const string CursorOption = "--cursor";

    /// <summary>The ordered input option.</summary>
    private const string SequenceOption = "--sequence";

    /// <summary>The raw input option.</summary>
    private const string TextOption = "--text";

    /// <summary>The standard input option.</summary>
    private const string StdinOption = "--stdin";

    /// <summary>The polling option.</summary>
    private const string WaitOption = "--wait";

    /// <summary>The command deadline option.</summary>
    private const string TimeoutOption = "--timeout";

    /// <summary>The explicit local owner option.</summary>
    private const string LocalOption = "--local";

    /// <summary>The dedicated terminal profile option.</summary>
    private const string ConfigOption = "--config";

    /// <summary>The paired Master name option for local consent.</summary>
    private const string MasterOption = "--master";

    /// <summary>The default command timeout in seconds.</summary>
    private const int DefaultTimeoutSeconds = 30;

    /// <summary>The greatest command timeout in seconds.</summary>
    private const int MaximumTimeoutSeconds = 300;

    /// <summary>The default terminal width.</summary>
    private const int DefaultColumns = 100;

    /// <summary>The default terminal height.</summary>
    private const int DefaultRows = 30;

    /// <summary>The lowest permitted width.</summary>
    private const int MinimumColumns = 20;

    /// <summary>The greatest permitted width.</summary>
    private const int MaximumColumns = 300;

    /// <summary>The lowest permitted height.</summary>
    private const int MinimumRows = 5;

    /// <summary>The greatest permitted height.</summary>
    private const int MaximumRows = 100;

    /// <summary>Gets whether terminal input is read verbatim from stdin.</summary>
    internal bool UsesStdin { get; init; }

    /// <summary>Gets whether read polls until output, closure or timeout.</summary>
    internal bool Waits { get; init; }

    /// <summary>Gets the bounded command deadline.</summary>
    internal int TimeoutSeconds { get; init; } = DefaultTimeoutSeconds;

    /// <summary>Gets whether the local owner profile was explicitly selected.</summary>
    internal bool UsesLocal { get; init; }

    /// <summary>Gets the dedicated terminal profile path.</summary>
    internal string Config { get; init; } = string.Empty;

    /// <summary>Gets the paired Master whose consent is changed, or empty for local.</summary>
    internal string MasterName { get; init; } = string.Empty;

    /// <summary>Validates options before any connection or stdin read.</summary>
    /// <param name="args">The operation and option pairs.</param>
    /// <returns>The parsed terminal command.</returns>
    /// <exception cref="ArgumentException">An operation or option is invalid.</exception>
    internal static TerminalOptions Parse(string[] args)
    {
        if (args.Length == 0 || !IsAction(args[0]))
        {
            throw new ArgumentException("Use terminal allow, revoke, create, read, wait, send, resize or close.");
        }

        var action = args[0];
        var values = ReadValues(args);
        ValidateOptions(action, values);
        var directory = ReadDirectory(action, values.GetValueOrDefault(DirectoryOption, string.Empty));
        var request = BuildRequest(action, values, directory);
        var local = ReadFlag(values, LocalOption);
        var config = values.GetValueOrDefault(ConfigOption, string.Empty);
        if (values.ContainsKey(ConfigOption))
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(config);
        }

        if (local && values.ContainsKey(ConfigOption))
        {
            throw new ArgumentException("Select either the local owner or one terminal profile.");
        }

        return new(action, request)
        {
            UsesStdin = ReadFlag(values, StdinOption),
            Waits = action == Wait || ReadFlag(values, WaitOption),
            TimeoutSeconds = ReadNumber(values, TimeoutOption, DefaultTimeoutSeconds, 1, MaximumTimeoutSeconds),
            UsesLocal = local,
            Config = config,
            MasterName = values.GetValueOrDefault(MasterOption, string.Empty),
        };
    }

    /// <summary>Checks the finite command set.</summary>
    /// <param name="action">The command word.</param>
    /// <returns>Whether the operation is supported.</returns>
    private static bool IsAction(string action) => action is Allow or Revoke or Create or Read or Send or Wait or Resize or Close;

    /// <summary>Builds the bounded request after checking its operation scope.</summary>
    /// <param name="action">The operation.</param>
    /// <param name="values">The supplied options.</param>
    /// <param name="directory">The exact project directory.</param>
    /// <returns>The host request.</returns>
    /// <exception cref="ArgumentException">A required identity, input or shell is invalid.</exception>
    private static TerminalRequest BuildRequest(string action, Dictionary<string, string> values, string directory)
    {
        var id = action is Allow or Revoke ? Guid.Empty : ReadId(values);
        var shell = values.GetValueOrDefault(ShellOption, "default");
        if (shell is not ("default" or "cmd" or "powershell" or "sh" or "bash" or "zsh"))
        {
            throw new ArgumentException("Select default, cmd, powershell, sh, bash or zsh.");
        }

        var text = values.GetValueOrDefault(TextOption, string.Empty);
        ValidateInput(action, values, text);
        return new(action == Wait ? Read : action)
        {
            SessionId = id,
            Folder = directory,
            Shell = shell,
            Input = text,
            Cursor = ReadLong(values, CursorOption, false),
            Sequence = ReadLong(values, SequenceOption, action == Send),
            Columns = ReadNumber(values, ColumnsOption, DefaultColumns, MinimumColumns, MaximumColumns),
            Rows = ReadNumber(values, RowsOption, DefaultRows, MinimumRows, MaximumRows),
        };
    }

    /// <summary>Validates the exact options supported by the selected operation.</summary>
    /// <param name="action">The operation.</param>
    /// <param name="values">The supplied options.</param>
    /// <exception cref="ArgumentException">An unrelated or required option is invalid.</exception>
    private static void ValidateOptions(string action, Dictionary<string, string> values)
    {
        var allowed = action switch
        {
            Allow or Revoke => new[] { DirectoryOption, MasterOption },
            Create => [IdOption, DirectoryOption, ShellOption, ColumnsOption, RowsOption, LocalOption, ConfigOption, TimeoutOption],
            Read or Wait => [IdOption, CursorOption, WaitOption, LocalOption, ConfigOption, TimeoutOption],
            Send => [IdOption, SequenceOption, TextOption, StdinOption, LocalOption, ConfigOption, TimeoutOption],
            Resize => [IdOption, ColumnsOption, RowsOption, LocalOption, ConfigOption, TimeoutOption],
            _ => [IdOption, LocalOption, ConfigOption, TimeoutOption],
        };
        foreach (var name in values.Keys)
        {
            if (!Array.Exists(allowed, candidate => candidate == name))
            {
                throw new ArgumentException("An option is not supported by this terminal operation.");
            }
        }

        if (action == Resize && (!values.ContainsKey(ColumnsOption) || !values.ContainsKey(RowsOption)))
        {
            throw new ArgumentException("Resize requires both --columns and --rows.");
        }
    }

    /// <summary>Validates raw input without trimming carriage returns or control keys.</summary>
    /// <param name="action">The operation.</param>
    /// <param name="values">The supplied options.</param>
    /// <param name="text">The command-line input.</param>
    /// <exception cref="ArgumentException">The input source is ambiguous or absent.</exception>
    private static void ValidateInput(string action, Dictionary<string, string> values, string text)
    {
        if (action != Send)
        {
            return;
        }

        var stdin = ReadFlag(values, StdinOption);
        if (stdin == values.ContainsKey(TextOption) || (!stdin && text.Length == 0))
        {
            throw new ArgumentException("Send requires exactly one of --text <raw-input> or --stdin true.");
        }

        TerminalExchange.ValidateInput(text);
    }

    /// <summary>Reads unique option pairs.</summary>
    /// <param name="args">The operation and pairs.</param>
    /// <returns>The supplied values.</returns>
    /// <exception cref="ArgumentException">A pair is incomplete or repeated.</exception>
    private static Dictionary<string, string> ReadValues(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 1; index < args.Length; index += PairWords)
        {
            if (index + 1 >= args.Length || !values.TryAdd(args[index], args[index + 1]))
            {
                throw new ArgumentException("Terminal options must be unique name and value pairs.");
            }
        }

        return values;
    }

    /// <summary>Reads a client-generated session identity.</summary>
    /// <param name="values">The supplied options.</param>
    /// <returns>The stable session identifier.</returns>
    /// <exception cref="ArgumentException">The identity is missing or empty.</exception>
    private static Guid ReadId(Dictionary<string, string> values)
    {
        if (!Guid.TryParse(values.GetValueOrDefault(IdOption), out var id) || id == Guid.Empty)
        {
            throw new ArgumentException("Supply a nonempty --id UUID and reuse it when retrying.");
        }

        return id;
    }

    /// <summary>Reads a required absolute project folder for create or consent.</summary>
    /// <param name="action">The selected action.</param>
    /// <param name="directory">The supplied folder.</param>
    /// <returns>The exact supplied folder, without broadening authorization.</returns>
    /// <exception cref="ArgumentException">A required folder is missing or relative.</exception>
    private static string ReadDirectory(string action, string directory)
    {
        if (action is Create or Allow or Revoke && (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory)))
        {
            throw new ArgumentException("Supply the exact absolute project folder with --directory.");
        }

        return directory;
    }

    /// <summary>Reads a boolean option.</summary>
    /// <param name="values">The supplied options.</param>
    /// <param name="name">The option.</param>
    /// <returns>The explicit choice or false when absent.</returns>
    /// <exception cref="ArgumentException">The value is not boolean.</exception>
    private static bool ReadFlag(Dictionary<string, string> values, string name)
    {
        if (!values.TryGetValue(name, out var text))
        {
            return false;
        }

        return bool.TryParse(text, out var enabled) ? enabled : throw new ArgumentException("Terminal flags require true or false.");
    }

    /// <summary>Reads a bounded dimension or timeout.</summary>
    /// <param name="values">The supplied options.</param>
    /// <param name="name">The option.</param>
    /// <param name="fallback">The default value.</param>
    /// <param name="minimum">The inclusive lower limit.</param>
    /// <param name="maximum">The inclusive upper limit.</param>
    /// <returns>The validated number.</returns>
    /// <exception cref="ArgumentException">The number is invalid or out of range.</exception>
    private static int ReadNumber(Dictionary<string, string> values, string name, int fallback, int minimum, int maximum)
    {
        if (!values.TryGetValue(name, out var text))
        {
            return fallback;
        }

        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < minimum || number > maximum)
        {
            throw new ArgumentException("A terminal dimension or timeout is outside its supported range.");
        }

        return number;
    }

    /// <summary>Reads a nonnegative cursor or positive input sequence.</summary>
    /// <param name="values">The supplied options.</param>
    /// <param name="name">The option.</param>
    /// <param name="required">Whether a positive value is required.</param>
    /// <returns>The validated value or zero when absent.</returns>
    /// <exception cref="ArgumentException">The cursor or sequence is invalid.</exception>
    private static long ReadLong(Dictionary<string, string> values, string name, bool required)
    {
        if (!values.TryGetValue(name, out var text) && !required)
        {
            return 0;
        }

        var minimum = required ? 1 : 0;
        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < minimum)
        {
            throw new ArgumentException("Supply a nonnegative cursor and a positive --sequence for send.");
        }

        return number;
    }
}
