// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Reads what an agent wants to know, and writes the answers. Claude and Codex describe a question with nearly the same words.</summary>
internal static class QuestionList
{
    /// <summary>What an agent hears when a person has allowed it to go on without a word about the question.</summary>
    private const string NoAnswer = "No answer. Decide yourself.";

    /// <summary>Gets the name of the member with the answers.</summary>
    private static ReadOnlySpan<byte> Answers => "answers"u8;

    /// <summary>Gets the name of the member with the text of a question.</summary>
    private static ReadOnlySpan<byte> Question => "question"u8;

    /// <summary>Reads the questions of an agent.</summary>
    /// <param name="questions">The list of questions.</param>
    /// <returns>The questions.</returns>
    internal static AgentQuestion[] Read(JsonCursor questions)
    {
        var found = new List<AgentQuestion>();
        while (questions.MoveNext(out var question))
        {
            var options = new List<QuestionOption>();
            var suggested = question["options"u8];
            while (suggested.MoveNext(out var option))
            {
                options.Add(new(option["label"u8].GetString(), option["description"u8].GetString()));
            }

            found.Add(new(question["header"u8].GetString(), question[Question].GetString(), question["multiSelect"u8].Token == JsonTokenType.True, [.. options]));
        }

        return [.. found];
    }

    /// <summary>Writes the input of Claude's question again, with the answers in it.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="input">The input.</param>
    /// <param name="answer">The answers.</param>
    internal static void WriteInput(Utf8JsonWriter writer, byte[] input, RunAnswer answer)
    {
        writer.WriteStartObject();
        var root = new JsonCursor(input);
        while (root.MoveNext(out var name, out var value))
        {
            if (name == "answers")
            {
                continue;
            }

            writer.WritePropertyName(name);
            writer.WriteRawValue(value.CopyRaw(input), skipInputValidation: true);
        }

        writer.WriteStartObject(Answers);
        var questions = new JsonCursor(input)["questions"u8];
        for (var index = 0; questions.MoveNext(out var question); index++)
        {
            writer.WriteString(question[Question].GetString(), GetText(answer, index));
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    /// <summary>Writes the answers for Codex, which gives each question a name.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="names">The names of the questions.</param>
    /// <param name="answer">The answers.</param>
    internal static void WriteResult(Utf8JsonWriter writer, string[] names, RunAnswer answer)
    {
        writer.WriteStartObject(Answers);
        for (var index = 0; index < names.Length; index++)
        {
            writer.WriteStartObject(names[index]);
            writer.WriteStartArray(Answers);
            writer.WriteStringValue(GetText(answer, index));
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    /// <summary>Gets the answer to one question. An older master can only say yes.</summary>
    /// <param name="answer">The answers.</param>
    /// <param name="index">The place of the question.</param>
    /// <returns>The answer.</returns>
    private static string GetText(RunAnswer answer, int index) => answer.GetText(index) is { Length: > 0 } text ? text : NoAnswer;
}
