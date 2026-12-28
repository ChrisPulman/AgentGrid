// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;

namespace AgentGrid.Node;

/// <summary>Evaluates the supported schema assertions.</summary>
internal static partial class TaskResultSchema
{
    /// <summary>Rejects ambiguous duplicate object members throughout the result.</summary>
    /// <param name="value">The parsed result.</param>
    /// <returns>Whether every object has unique property names.</returns>
    internal static bool UniqueObjects(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name) || !UniqueObjects(property.Value))
                {
                    return false;
                }
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                if (!UniqueObjects(item))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Checks a value against an already validated schema.</summary>
    /// <param name="schema">The validated schema.</param>
    /// <param name="value">The result value.</param>
    /// <returns>Whether all supported assertions hold.</returns>
    internal static bool Matches(JsonElement schema, JsonElement value)
    {
        if (schema.ValueKind != JsonValueKind.Object)
        {
            return schema.ValueKind == JsonValueKind.True;
        }

        if (schema.TryGetProperty(Type, out var kind) && !TypeMatches(kind.GetString(), value))
        {
            return false;
        }

        if (schema.TryGetProperty(Const, out var constant) && !JsonElement.DeepEquals(constant, value))
        {
            return false;
        }

        if (schema.TryGetProperty(Enum, out var choices) && !Enumerated(choices, value))
        {
            return false;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Object => ObjectMatches(schema, value),
            JsonValueKind.Array => ArrayMatches(schema, value),
            JsonValueKind.String => SizeMatches(schema, RuneCount(value.GetString()!), "minLength", "maxLength"),
            JsonValueKind.Number => NumberMatches(schema, value),
            _ => true,
        };
    }

    /// <summary>Checks the explicitly requested JSON type.</summary>
    /// <param name="kind">The schema type.</param>
    /// <param name="value">The value.</param>
    /// <returns>Whether the types match.</returns>
    private static bool TypeMatches(string? kind, JsonElement value) => kind switch
    {
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        "string" => value.ValueKind == JsonValueKind.String,
        "number" => value.ValueKind == JsonValueKind.Number,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number) && decimal.Truncate(number) == number,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "null" => value.ValueKind == JsonValueKind.Null,
        _ => false,
    };

    /// <summary>Checks required, named and additional object properties.</summary>
    /// <param name="schema">The object schema.</param>
    /// <param name="value">The object.</param>
    /// <returns>Whether the properties satisfy the schema.</returns>
    private static bool ObjectMatches(JsonElement schema, JsonElement value)
    {
        if (!RequiredMatches(schema, value))
        {
            return false;
        }

        _ = schema.TryGetProperty(Properties, out var properties);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in value.EnumerateObject())
        {
            if (!names.Add(item.Name))
            {
                return false;
            }

            if (properties.ValueKind == JsonValueKind.Object && properties.TryGetProperty(item.Name, out var child))
            {
                if (!Matches(child, item.Value))
                {
                    return false;
                }
            }
            else if (schema.TryGetProperty(Additional, out var additional) && !Matches(additional, item.Value))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks that required object keys are present.</summary>
    /// <param name="schema">The object schema.</param>
    /// <param name="value">The object.</param>
    /// <returns>Whether required names exist.</returns>
    private static bool RequiredMatches(JsonElement schema, JsonElement value)
    {
        if (!schema.TryGetProperty(Required, out var required))
        {
            return true;
        }

        foreach (var name in required.EnumerateArray())
        {
            if (!value.TryGetProperty(name.GetString()!, out _))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks array bounds and homogeneous items.</summary>
    /// <param name="schema">The array schema.</param>
    /// <param name="value">The array.</param>
    /// <returns>Whether every item satisfies the schema.</returns>
    private static bool ArrayMatches(JsonElement schema, JsonElement value)
    {
        if (!SizeMatches(schema, value.GetArrayLength(), "minItems", "maxItems"))
        {
            return false;
        }

        if (schema.TryGetProperty(Items, out var items))
        {
            foreach (var item in value.EnumerateArray())
            {
                if (!Matches(items, item))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Checks representable decimal bounds without rounding through floating point.</summary>
    /// <param name="schema">The schema.</param>
    /// <param name="value">The number.</param>
    /// <returns>Whether the declared bounds hold.</returns>
    private static bool NumberMatches(JsonElement schema, JsonElement value)
    {
        var low = schema.TryGetProperty("minimum", out var minimum);
        var high = schema.TryGetProperty("maximum", out var maximum);
        if (!low && !high)
        {
            return true;
        }

        return value.TryGetDecimal(out var number) && (!low || number >= minimum.GetDecimal()) && (!high || number <= maximum.GetDecimal());
    }

    /// <summary>Checks an integer size against optional bounds.</summary>
    /// <param name="schema">The schema.</param>
    /// <param name="size">The size.</param>
    /// <param name="low">The minimum keyword.</param>
    /// <param name="high">The maximum keyword.</param>
    /// <returns>Whether the bounds hold.</returns>
    private static bool SizeMatches(JsonElement schema, int size, string low, string high) =>
        (!schema.TryGetProperty(low, out var minimum) || size >= minimum.GetInt32())
        && (!schema.TryGetProperty(high, out var maximum) || size <= maximum.GetInt32());

    /// <summary>Counts Unicode scalar values for JSON Schema string length.</summary>
    /// <param name="text">The string.</param>
    /// <returns>The scalar count.</returns>
    private static int RuneCount(string text)
    {
        var count = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            _ = rune;
            count++;
        }

        return count;
    }

    /// <summary>Checks semantic JSON equality against an enumeration.</summary>
    /// <param name="choices">The enumeration.</param>
    /// <param name="value">The value.</param>
    /// <returns>Whether an entry matches.</returns>
    private static bool Enumerated(JsonElement choices, JsonElement value)
    {
        foreach (var choice in choices.EnumerateArray())
        {
            if (JsonElement.DeepEquals(choice, value))
            {
                return true;
            }
        }

        return false;
    }
}
