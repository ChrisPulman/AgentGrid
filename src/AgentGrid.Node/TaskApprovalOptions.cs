// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;

namespace AgentGrid.Node;

/// <summary>An explicit answer bound to the inspected pending question.</summary>
/// <param name="Id">Owning task.</param>
/// <param name="Question">Pending approval number.</param>
/// <param name="Sequence">Inspected event sequence.</param>
/// <param name="Allowed">Whether the action is approved.</param>
/// <param name="Text">Answer to a single text question.</param>
internal sealed record TaskApprovalOptions(Guid Id, int Question, uint Sequence, bool Allowed, string Text)
{
    /// <summary>The option name and value count.</summary>
    private const int PairWords = 2;

    /// <summary>Reads an exact, explicit response.</summary>
    /// <param name="args">The operation and option pairs.</param>
    /// <returns>The response.</returns>
    /// <exception cref="ArgumentException">The response is incomplete.</exception>
    internal static TaskApprovalOptions Parse(string[] args)
    {
        var values = ReadValues(args);
        var id = ReadId(values);
        var question = ReadQuestion(values);
        var sequence = ReadSequence(values);
        if (!bool.TryParse(values.GetValueOrDefault("--allow"), out var allowed))
        {
            throw new ArgumentException("Supply explicit --allow true or false.");
        }

        var text = values.GetValueOrDefault("--text", string.Empty);
        const int maximumText = 8000;
        if (text.Length > maximumText || (!allowed && text.Length > 0))
        {
            throw new ArgumentException("Use at most 8000 answer characters and omit text when declining.");
        }

        return new(id, question, sequence, allowed, text);
    }

    /// <summary>Reads unique response option pairs.</summary>
    /// <param name="args">The command words.</param>
    /// <returns>The supplied options.</returns>
    /// <exception cref="ArgumentException">An option is invalid.</exception>
    private static Dictionary<string, string> ReadValues(string[] args)
    {
        if (args is not ["resolve", ..])
        {
            throw new ArgumentException("Use approval resolve with the inspected task, question and sequence.");
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 1; index < args.Length; index += PairWords)
        {
            if (index + 1 == args.Length || args[index] is not ("--id" or "--question" or "--sequence" or "--allow" or "--text")
                || !values.TryAdd(args[index], args[index + 1]))
            {
                throw new ArgumentException("Approval options must be unique name and value pairs.");
            }
        }

        return values;
    }

    /// <summary>Reads the explicit task identity.</summary>
    /// <param name="values">The response options.</param>
    /// <returns>The task identifier.</returns>
    /// <exception cref="ArgumentException">The identity is invalid.</exception>
    private static Guid ReadId(Dictionary<string, string> values)
    {
        if (!Guid.TryParse(values.GetValueOrDefault("--id"), out var id) || id == Guid.Empty)
        {
            throw new ArgumentException("Supply a nonempty --id UUID.");
        }

        return id;
    }

    /// <summary>Reads the pending approval number.</summary>
    /// <param name="values">The response options.</param>
    /// <returns>The question number.</returns>
    /// <exception cref="ArgumentException">The number is invalid.</exception>
    private static int ReadQuestion(Dictionary<string, string> values)
    {
        if (!int.TryParse(values.GetValueOrDefault("--question"), NumberStyles.None, CultureInfo.InvariantCulture, out var question) || question <= 0)
        {
            throw new ArgumentException("Supply a positive --question number.");
        }

        return question;
    }

    /// <summary>Reads the inspected event sequence.</summary>
    /// <param name="values">The response options.</param>
    /// <returns>The event sequence.</returns>
    /// <exception cref="ArgumentException">The sequence is invalid.</exception>
    private static uint ReadSequence(Dictionary<string, string> values)
    {
        if (!uint.TryParse(values.GetValueOrDefault("--sequence"), NumberStyles.None, CultureInfo.InvariantCulture, out var sequence) || sequence == 0)
        {
            throw new ArgumentException("Supply a positive --sequence number.");
        }

        return sequence;
    }
}
