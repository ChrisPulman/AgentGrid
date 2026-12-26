// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Turns the form of an MCP server into questions, and the answers into what the server expects.</summary>
/// <param name="fields">The name and the type of each field.</param>
/// <param name="questions">The questions, one for each field.</param>
internal sealed class QuestionForm((string Name, string Type)[] fields, AgentQuestion[] questions)
{
    /// <summary>What a person chooses for yes.</summary>
    private const string Yes = "Yes";

    /// <summary>What separates the answers to one question.</summary>
    private const string Separator = ", ";

    /// <summary>Gets the questions. The list is empty when the server only wants a yes.</summary>
    public AgentQuestion[] Questions => questions;

    /// <summary>Reads a form.</summary>
    /// <param name="schema">The description of the form.</param>
    /// <returns>The form.</returns>
    internal static QuestionForm Read(JsonCursor schema)
    {
        var fields = new List<(string Name, string Type)>();
        var questions = new List<AgentQuestion>();
        var properties = schema["properties"u8];
        while (properties.MoveNext(out var name, out var field))
        {
            var type = field[JsonNames.Type].GetString();
            var title = field["title"u8].GetString();
            var text = field["description"u8].GetString();
            var choices = type switch
            {
                "boolean" => [Yes, "No"],
                "array" => ReadChoices(field["items"u8]),
                _ => ReadChoices(field),
            };
            fields.Add((name, type));
            questions.Add(new(title, text.Length > 0 ? text : name, type == "array", Array.ConvertAll(choices, static choice => new QuestionOption(choice, string.Empty))));
        }

        return new([.. fields], [.. questions]);
    }

    /// <summary>Writes the answers.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="answer">The answers.</param>
    internal void Write(Utf8JsonWriter writer, RunAnswer answer)
    {
        writer.WriteString("action", answer.IsAllowed ? "accept" : "decline");
        if (!answer.IsAllowed)
        {
            return;
        }

        writer.WriteStartObject(JsonNames.Content);
        for (var index = 0; index < fields.Length; index++)
        {
            var (name, type) = fields[index];
            var text = answer.GetText(index);
            switch (type)
            {
                case "boolean":
                    {
                        writer.WriteBoolean(name, text == Yes);
                        break;
                    }

                case "number" or "integer" when double.TryParse(text, CultureInfo.InvariantCulture, out var number):
                    {
                        writer.WriteNumber(name, number);
                        break;
                    }

                case "array":
                    {
                        writer.WriteStartArray(name);
                        foreach (var part in text.Split(Separator, StringSplitOptions.RemoveEmptyEntries))
                        {
                            writer.WriteStringValue(part);
                        }

                        writer.WriteEndArray();
                        break;
                    }

                default:
                    {
                        writer.WriteString(name, text);
                        break;
                    }
            }
        }

        writer.WriteEndObject();
    }

    /// <summary>Reads the values that a field allows.</summary>
    /// <param name="field">The field.</param>
    /// <returns>The values, or none when it takes any.</returns>
    private static string[] ReadChoices(JsonCursor field)
    {
        var values = JsonLists.ReadStrings(field["enum"u8]);
        values = values.Length > 0 ? values : JsonLists.ReadStrings(field["oneOf"u8], "const"u8);
        return values.Length > 0 ? values : JsonLists.ReadStrings(field["anyOf"u8], "const"u8);
    }
}
