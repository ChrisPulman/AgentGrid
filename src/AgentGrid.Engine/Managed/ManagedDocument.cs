// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.Engine.Managed;

/// <summary>Validates a complete policy before any of its values participate in resolution.</summary>
internal sealed class ManagedDocument
{
    /// <summary>Maximum permitted document nesting.</summary>
    private const int Depth = 4;

    /// <summary>Gets validated values with their canonical spelling.</summary>
    internal Dictionary<string, string> Values { get; } = [with(StringComparer.Ordinal)];

    /// <summary>Gets the locks declared by a trusted policy.</summary>
    internal HashSet<string> Locks { get; } = [with(StringComparer.Ordinal)];

    /// <summary>Parses a single strict document and validates any expiry against the supplied clock.</summary>
    /// <param name="layer">The host-selected layer.</param>
    /// <param name="now">The inspection instant.</param>
    /// <returns>The validated settings.</returns>
    /// <exception cref="InvalidOperationException">The source is invalid or stale.</exception>
    internal static ManagedDocument Parse(ManagedLayer layer, DateTimeOffset now)
    {
        try
        {
            using var json = JsonDocument.Parse(layer.Json, new JsonDocumentOptions { MaxDepth = Depth });
            var document = new ManagedDocument();
            document.Load(json.RootElement, layer, now);
            return document;
        }
        catch (Exception error) when (error is JsonException or FormatException or InvalidOperationException)
        {
            throw new InvalidOperationException($"{layer.Source} settings are invalid or expired. Review the schema, locks and expiresUtc.");
        }
    }

    /// <summary>Checks that the deadline is absolute and strictly in the future.</summary>
    /// <param name="value">The supplied deadline.</param>
    /// <param name="now">The current instant.</param>
    /// <exception cref="FormatException">The deadline is stale or lacks an explicit UTC zone.</exception>
    private static void CheckDeadline(JsonElement value, DateTimeOffset now)
    {
        if (value.GetString() is not { } text || !text.EndsWith('Z') || !value.TryGetDateTimeOffset(out var expires) || expires <= now)
        {
            throw new FormatException();
        }
    }

    /// <summary>Accepts only known names and values supported by the execution gate.</summary>
    /// <param name="item">One configuration field.</param>
    /// <returns>The canonical value.</returns>
    /// <exception cref="FormatException">The setting is unknown or outside its permitted domain.</exception>
    private static string Read(JsonProperty item) => item.Name switch
    {
        ManagedRules.Permission => ReadPermission(item.Value),
        ManagedRules.Effort when item.Value.GetString() is "low" or "medium" or "high" or "xhigh" => item.Value.GetString()!,
        ManagedRules.Cloud or ManagedRules.Tools or ManagedRules.Secrets or ManagedRules.Export or ManagedRules.Memory => item.Value.GetBoolean().ToString(),
        _ => throw new FormatException(),
    };

    /// <summary>Accepts exact named permissions only.</summary>
    /// <param name="value">Candidate limit.</param>
    /// <returns>Validated permission.</returns>
    /// <exception cref="FormatException">The value is unsupported.</exception>
    private static string ReadPermission(JsonElement value) => value.GetString() is "ReadOnly" or "Supervised" or "AutoEdit" or "Full" ? value.GetString()! : throw new FormatException();

    /// <summary>Rejects duplicate properties, unsupported locks and unbounded remote lifetimes.</summary>
    /// <param name="root">Root object.</param>
    /// <param name="layer">Trusted identity of the source.</param>
    /// <param name="now">The current instant.</param>
    /// <exception cref="FormatException">The document is ambiguous or incomplete.</exception>
    private void Load(JsonElement root, ManagedLayer layer, DateTimeOffset now)
    {
        const string deadline = "expiresUtc";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in root.EnumerateObject())
        {
            if (!seen.Add(item.Name))
            {
                throw new FormatException();
            }

            switch (item.Name)
            {
                case deadline:
                {
                    CheckDeadline(item.Value, now);
                    break;
                }

                case "locked":
                {
                    ReadLocks(item.Value, layer.Source);
                    break;
                }

                default:
                {
                    Values.Add(item.Name, Read(item));
                    break;
                }
            }
        }

        if ((layer.Remote && !seen.Contains(deadline)) || !Locks.IsSubsetOf(Values.Keys))
        {
            throw new FormatException();
        }
    }

    /// <summary>Limits locks to explicit machine and managed sources.</summary>
    /// <param name="array">Lock names.</param>
    /// <param name="source">The trusted layer label.</param>
    /// <exception cref="FormatException">A lock is repeated or unauthorized.</exception>
    private void ReadLocks(JsonElement array, string source)
    {
        if (source is not ("Machine" or "Remote"))
        {
            throw new FormatException();
        }

        foreach (var name in array.EnumerateArray())
        {
            if (name.GetString() is not { } key || !Locks.Add(key))
            {
                throw new FormatException();
            }
        }
    }
}
