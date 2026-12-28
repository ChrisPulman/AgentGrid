// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.SharedTools;

/// <summary>Validates registrations before committing any state.</summary>
internal sealed partial class SharedToolStore
{
    /// <summary>Maximum registration identifier length.</summary>
    private const int MaximumName = 48;

    /// <summary>Maximum MCP tool name length and tool count.</summary>
    private const int MaximumTools = 64;

    /// <summary>Maximum markdown character count.</summary>
    private const int MaximumSkill = 16_000;

    /// <summary>Maximum remote URL length.</summary>
    private const int MaximumUrl = 2048;

    /// <summary>Validates a complete registration without retaining it.</summary>
    /// <param name="item">The registration.</param>
    /// <exception cref="ArgumentException">The registration is invalid.</exception>
    internal static void Validate(SharedTool item)
    {
        ArgumentNullException.ThrowIfNull(item);
        ValidateName(item.Name);
        if (string.IsNullOrWhiteSpace(item.Version) || item.Version.Length > MaximumName || ContainsControl(item.Version))
        {
            throw new ArgumentException("A bounded version is required.", nameof(item));
        }

        ArgumentNullException.ThrowIfNull(item.Skill);
        ArgumentNullException.ThrowIfNull(item.Credential);
        ArgumentNullException.ThrowIfNull(item.Url);
        ArgumentNullException.ThrowIfNull(item.Tools);
        if (item.Skill.Length > 0)
        {
            ValidateSkill(item);
            return;
        }

        ValidateServer(item);
    }

    /// <summary>Checks the markdown-only registration shape.</summary>
    /// <param name="item">The registration.</param>
    /// <exception cref="ArgumentException">The markdown registration contains server configuration.</exception>
    private static void ValidateSkill(SharedTool item)
    {
        if (item.Skill.Length > MaximumSkill || string.IsNullOrWhiteSpace(item.Skill) || item.Url.Length != 0 || item.Credential.Length != 0 || item.Tools.Length != 0)
        {
            throw new ArgumentException("A skill requires bounded markdown and no server fields.", nameof(item));
        }
    }

    /// <summary>Checks server URL, credential reference and advertised tools.</summary>
    /// <param name="item">The registration.</param>
    /// <exception cref="ArgumentException">The server registration is invalid.</exception>
    private static void ValidateServer(SharedTool item)
    {
        if (item.Url.Length > MaximumUrl || !Uri.TryCreate(item.Url, UriKind.Absolute, out var uri) || !SafeUrl(uri))
        {
            throw new ArgumentException("A clean HTTPS or loopback HTTP server URL is required.", nameof(item));
        }

        if (item.Credential.Length > 0 && (!item.Credential.StartsWith("AGENTGRID_MCP_", StringComparison.Ordinal) || !Identifier(item.Credential, MaximumTools, false)))
        {
            throw new ArgumentException("Credentials must name an AGENTGRID_MCP_ environment variable.", nameof(item));
        }

        if (item.Tools.Length > MaximumTools)
        {
            throw new ArgumentException("The server advertises too many tools.", nameof(item));
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in item.Tools)
        {
            if (!ValidTool(name, names))
            {
                throw new ArgumentException("Tool names must be valid, unique and unreserved.", nameof(item));
            }
        }
    }

    /// <summary>Checks one unreserved tool and records its unique name.</summary>
    /// <param name="name">The tool name.</param>
    /// <param name="names">Previously advertised names.</param>
    /// <returns>Whether the tool can be advertised.</returns>
    private static bool ValidTool(string name, HashSet<string> names) => Identifier(name, MaximumTools, true)
        && names.Add(name) && !string.Equals(name, "agentgrid_memory", StringComparison.OrdinalIgnoreCase);

    /// <summary>Checks scheme and excludes URL-carried authority.</summary>
    /// <param name="uri">The absolute URI.</param>
    /// <returns>Whether the URI is suitable for a server.</returns>
    private static bool SafeUrl(Uri uri) => uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));

    /// <summary>Checks a registration name.</summary>
    /// <param name="name">The name.</param>
    /// <exception cref="ArgumentException">The name is unsafe or reserved.</exception>
    private static void ValidateName(string name)
    {
        if (!Identifier(name, MaximumName, true) || name.Contains('.', StringComparison.Ordinal) || string.Equals(name, "agentgrid_memory", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("A bounded, unreserved ASCII identifier is required.", nameof(name));
        }
    }

    /// <summary>Checks a bounded ASCII identifier.</summary>
    /// <param name="value">The identifier.</param>
    /// <param name="maximum">Maximum characters.</param>
    /// <param name="punctuation">Whether MCP dash and dot characters are accepted.</param>
    /// <returns>Whether the identifier is valid.</returns>
    private static bool Identifier(string? value, int maximum, bool punctuation)
    {
        if (string.IsNullOrEmpty(value) || value.Length > maximum)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!(char.IsAsciiLetterOrDigit(character) || character == '_' || (punctuation && character is '-' or '.')))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks the uppercase hash used by pairing.</summary>
    /// <param name="value">The hash.</param>
    /// <returns>Whether every character is an uppercase hexadecimal digit.</returns>
    private static bool Hex(string value)
    {
        foreach (var character in value)
        {
            if (character is not (>= '0' and <= '9' or >= 'A' and <= 'F'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks for control characters in display metadata.</summary>
    /// <param name="value">The metadata.</param>
    /// <returns>Whether a control character is present.</returns>
    private static bool ContainsControl(string value)
    {
        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks all snapshots and disallows collisions between active server tools.</summary>
    /// <param name="state">The state.</param>
    /// <exception cref="IOException">The state exceeds its limits or is inconsistent.</exception>
    private static void ValidateState(Dictionary<string, Entry> state)
    {
        if (state.Count > MaximumItems)
        {
            throw new IOException("A project can register at most 32 shared tools.");
        }

        var tools = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in state.Values)
        {
            Validate(entry.Current);
            ValidatePrevious(entry);
            foreach (var name in entry.Current.Tools)
            {
                if (!tools.Add(name))
                {
                    throw new IOException("Active MCP servers cannot advertise duplicate tool names.");
                }
            }
        }
    }

    /// <summary>Checks durable revision and rollback invariants.</summary>
    /// <param name="entry">The entry.</param>
    /// <exception cref="IOException">The revisions or rollback scope are inconsistent.</exception>
    private static void ValidatePrevious(Entry entry)
    {
        if (entry.Current.Revision == Guid.Empty)
        {
            throw new IOException("A shared tool revision is missing.");
        }

        if (entry.Previous is not { } previous)
        {
            return;
        }

        Validate(previous);
        if (previous.Revision == Guid.Empty || previous.Revision == entry.Current.Revision || previous.Name != entry.Current.Name)
        {
            throw new IOException("The rollback snapshot is invalid.");
        }
    }
}
