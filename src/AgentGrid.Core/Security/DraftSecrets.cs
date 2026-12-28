// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace AgentGrid.Core.Security;

/// <summary>Finds recognizable pasted credentials without retaining or reporting their values.</summary>
internal static partial class DraftSecrets
{
    /// <summary>The replacement for a detected credential.</summary>
    private const string Replacement = "[REDACTED]";

    /// <summary>The bounded regex matching time in milliseconds.</summary>
    private const int MatchTimeoutMilliseconds = 1000;

    /// <summary>Concrete provider tokens, private key payloads, and explicit bearer credentials.</summary>
    private const string CredentialPattern =
        @"\b(?:gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,}|sk-(?:proj-|ant-api03-)?[A-Za-z0-9_-]{20,}|ops_[A-Za-z0-9_-]{20,}"
        + @"|xox[baprs]-[A-Za-z0-9-]{20,}|(?:AKIA|ASIA)[A-Z0-9]{16})\b"
        + @"|-{5}BEGIN (?:RSA |EC |OPENSSH |DSA |ENCRYPTED )?PRIVATE KEY-{5}\s+[A-Za-z0-9+/=\r\n]{32,}"
        + "(?:-{5}END (?:RSA |EC |OPENSSH |DSA |ENCRYPTED )?PRIVATE KEY-{5})?"
        + @"|(?i:\bAuthorization\s*:\s*Bearer\s+)[A-Za-z0-9+/_.=-]{20,}";

    /// <summary>Concrete assignment values, excluding interpolation and property access expressions.</summary>
    private const string AssignmentPattern =
        @"(?i:\b(?:api[_-]?key|access[_-]?token|client[_-]?secret|password|AWS_SECRET_ACCESS_KEY|OP_SERVICE_ACCOUNT_TOKEN|MCP[_A-Za-z]*TOKEN)\b)"
        + """\s*[=:]\s*["']?(?<value>[A-Za-z0-9+/_=-]{24,})["']?""";

    /// <summary>Checks draft text for recognizable credential values.</summary>
    /// <param name="text">The text to inspect locally.</param>
    /// <returns>Whether the text includes a likely credential.</returns>
    internal static bool Contains(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        if (Credentials().IsMatch(text))
        {
            return true;
        }

        var matches = Assignments().Matches(text);
        for (var index = 0; index < matches.Count; index++)
        {
            if (IsConcreteValue(matches[index].Groups["value"].ValueSpan))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Removes recognizable credentials while retaining surrounding instructions.</summary>
    /// <param name="text">The text to redact locally.</param>
    /// <returns>The text with suspected credentials replaced.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string Redact(string text) => Assignments().Replace(Credentials().Replace(text, Replacement), RedactAssignment);

    /// <summary>Replaces an assignment only when its value resembles credential material.</summary>
    /// <param name="match">The locally matched assignment.</param>
    /// <returns>The safe replacement or original noncredential text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string RedactAssignment(Match match) => IsConcreteValue(match.Groups["value"].ValueSpan) ? Replacement : match.Value;

    /// <summary>Requires both a letter and digit to avoid warning about ordinary identifier references.</summary>
    /// <param name="value">The concrete assignment candidate.</param>
    /// <returns>Whether the candidate includes mixed credential characters.</returns>
    private static bool IsConcreteValue(ReadOnlySpan<char> value)
    {
        var hasLetter = false;
        var hasDigit = false;
        foreach (var character in value)
        {
            hasLetter |= char.IsAsciiLetter(character);
            hasDigit |= char.IsAsciiDigit(character);
        }

        return hasLetter && hasDigit;
    }

    /// <summary>Matches recognizable credential families with a bounded timeout.</summary>
    /// <returns>The locally generated matcher.</returns>
    [GeneratedRegex(CredentialPattern, RegexOptions.CultureInvariant, MatchTimeoutMilliseconds)]
    private static partial Regex Credentials();

    /// <summary>Matches credential assignments with a bounded timeout.</summary>
    /// <returns>The locally generated matcher.</returns>
    [GeneratedRegex(AssignmentPattern, RegexOptions.CultureInvariant, MatchTimeoutMilliseconds)]
    private static partial Regex Assignments();
}
