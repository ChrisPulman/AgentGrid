// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.Node;

/// <summary>Validates a deliberately bounded JSON Schema subset and evaluates JSON values.</summary>
internal static partial class TaskResultSchema
{
    /// <summary>The schema nesting bound.</summary>
    private const int MaximumDepth = 32;

    /// <summary>The type keyword.</summary>
    private const string Type = "type";

    /// <summary>The property schema keyword.</summary>
    private const string Properties = "properties";

    /// <summary>The required property keyword.</summary>
    private const string Required = "required";

    /// <summary>The extra property keyword.</summary>
    private const string Additional = "additionalProperties";

    /// <summary>The array item schema keyword.</summary>
    private const string Items = "items";

    /// <summary>The enumeration keyword.</summary>
    private const string Enum = "enum";

    /// <summary>The constant keyword.</summary>
    private const string Const = "const";

    /// <summary>Rejects unsupported keywords and malformed assertions before a connection is made.</summary>
    /// <param name="schema">The schema.</param>
    /// <param name="depth">The nesting depth.</param>
    /// <exception cref="ArgumentException">The schema is malformed or unsupported.</exception>
    internal static void Require(JsonElement schema, int depth = 0)
    {
        if (depth > MaximumDepth || schema.ValueKind is not (JsonValueKind.Object or JsonValueKind.True or JsonValueKind.False))
        {
            throw new ArgumentException("Use an object or boolean schema within 32 nested levels.");
        }

        if (schema.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in schema.EnumerateObject())
        {
            if (!names.Add(item.Name) || !KeywordValid(item.Name, item.Value, depth))
            {
                throw new ArgumentException("Schema contains an unsupported, repeated or malformed keyword.");
            }
        }
    }

    /// <summary>Checks one supported keyword and its nested schemas.</summary>
    /// <param name="name">The keyword.</param>
    /// <param name="value">Its value.</param>
    /// <param name="depth">The parent depth.</param>
    /// <returns>Whether the assertion is supported and well formed.</returns>
    private static bool KeywordValid(string name, JsonElement value, int depth)
    {
        switch (name)
        {
            case Type:
                return value.ValueKind == JsonValueKind.String && TypeName(value.GetString());
            case Properties:
                return PropertySchemas(value, depth);
            case Required:
                return UniqueStrings(value);
            case Additional or Items:
            {
                Require(value, depth + 1);
                return true;
            }

            case Enum:
                return value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0;
            case Const:
                return true;
            default:
                return ScalarKeyword(name, value);
        }
    }

    /// <summary>Checks a supported type name.</summary>
    /// <param name="name">The name.</param>
    /// <returns>Whether the type is supported.</returns>
    private static bool TypeName(string? name) => name is "object" or "array" or "string" or "number" or "integer" or "boolean" or "null";

    /// <summary>Checks scalar constraints and harmless schema metadata.</summary>
    /// <param name="name">The keyword.</param>
    /// <param name="value">Its value.</param>
    /// <returns>Whether the keyword is well formed.</returns>
    private static bool ScalarKeyword(string name, JsonElement value) => name switch
    {
        "minLength" or "maxLength" or "minItems" or "maxItems" => ValidBound(value),
        "minimum" or "maximum" => value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out _),
        "title" or "description" => value.ValueKind == JsonValueKind.String,
        "$schema" => value.ValueKind == JsonValueKind.String && value.GetString() is "https://json-schema.org/draft/2020-12/schema" or "https://json-schema.org/draft/2019-09/schema",
        _ => false,
    };

    /// <summary>Checks a nonnegative integral bound.</summary>
    /// <param name="value">Constraint value.</param>
    /// <returns>Whether the value is supported.</returns>
    private static bool ValidBound(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var bound) && bound >= 0;

    /// <summary>Checks named nested schemas and rejects duplicate property names.</summary>
    /// <param name="value">The property map.</param>
    /// <param name="depth">The current depth.</param>
    /// <returns>Whether the map is valid.</returns>
    private static bool PropertySchemas(JsonElement value, int depth)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            if (!names.Add(property.Name))
            {
                return false;
            }

            Require(property.Value, depth + 1);
        }

        return true;
    }

    /// <summary>Checks a set of required property names.</summary>
    /// <param name="value">The array.</param>
    /// <returns>Whether every entry is a unique string.</returns>
    private static bool UniqueStrings(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || !names.Add(item.GetString()!))
            {
                return false;
            }
        }

        return true;
    }
}
