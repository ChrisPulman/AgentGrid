// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using System.Text.Json;

namespace AgentGrid.Engine.Drivers;

/// <summary>Asks Copilot's server mode about the account, the models and the skills. That needs no conversation, so it leaves nothing in the owner's data.</summary>
/// <param name="start">Starts Copilot with arguments.</param>
/// <param name="patience">How long the answers may take.</param>
internal sealed class CopilotServer(Func<AgentSpec, IEnumerable<string>, AgentProcess> start, TimeSpan patience)
{
    /// <summary>The argument that starts the protocol for editors instead.</summary>
    private const string EditorArgument = "--acp";

    /// <summary>The arguments that start the server.</summary>
    private static readonly string[] _serving = ["--headless", "--no-auto-update", "--log-level", "none", "--stdio"];

    /// <summary>The variables with which Copilot works without an account at GitHub.</summary>
    private static readonly string[] _ownProviders = ["COPILOT_PROVIDER_BASE_URL", "COPILOT_OFFLINE", "COPILOT_PROVIDERS_CONFIG"];

    /// <summary>Checks whether the credits at GitHub say something about the agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <returns><see langword="false"/> when its owner pays another provider for the models.</returns>
    internal static bool UsesCredits(AgentSpec agent) =>
        !Array.Exists(_ownProviders, name => !string.IsNullOrEmpty(agent.Environment.GetValueOrDefault(name) ?? Environment.GetEnvironmentVariable(name)));

    /// <summary>Asks Copilot.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="questions">The questions.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>What Copilot has said in time.</returns>
    internal async Task<CopilotAnswers> AskAsync(AgentSpec agent, ImmutableArray<(int Id, string Method)> questions, CancellationToken cancellationToken)
    {
        var answers = new CopilotAnswers { UsesCredits = UsesCredits(agent) };
        if (agent.Arguments.Length > 0 && !agent.Arguments.Contains(EditorArgument))
        {
            // The owner starts Copilot in another way, which AgentGrid does not know.
            return answers;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(patience);
        try
        {
            await using var process = start(agent, [.. Array.FindAll(agent.Arguments, static argument => argument != EditorArgument), .. _serving]);
            await AskAsync(process, answers, questions, deadline.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or InvalidDataException or JsonException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // An older version does not have the server, or there is no network. What it has said so far is right.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }

        return answers;
    }

    /// <summary>Sends the questions and collects the answers.</summary>
    /// <param name="process">Copilot.</param>
    /// <param name="answers">Receives the answers.</param>
    /// <param name="questions">The questions.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>A task that ends with the last answer.</returns>
    private static async Task AskAsync(AgentProcess process, CopilotAnswers answers, ImmutableArray<(int Id, string Method)> questions, CancellationToken cancellationToken)
    {
        foreach (var question in questions)
        {
            await process.WriteFrameAsync(question, WriteQuestion, cancellationToken).ConfigureAwait(false);
        }

        for (var open = questions.Length; open > 0 && await process.ReadFrameAsync(cancellationToken).ConfigureAwait(false);)
        {
            var root = new JsonCursor(process.Line.Span);
            if (root[JsonNames.Method].Exists || !root[JsonNames.Id].Exists)
            {
                continue;
            }

            answers.Add(root[JsonNames.Id].GetInt64(), root[JsonNames.Result]);
            open--;
        }
    }

    /// <summary>Writes a question.</summary>
    /// <param name="writer">The target.</param>
    /// <param name="question">The question.</param>
    private static void WriteQuestion(Utf8JsonWriter writer, (int Id, string Method) question)
    {
        writer.WriteString("jsonrpc", "2.0");
        writer.WriteNumber(JsonNames.Id, question.Id);
        writer.WriteString(JsonNames.Method, question.Method);
        writer.WriteStartObject(JsonNames.Params);
        writer.WriteEndObject();
    }
}
