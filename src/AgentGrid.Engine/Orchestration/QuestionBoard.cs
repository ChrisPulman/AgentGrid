// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Runs;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Shows the questions of an orchestrator to the user and collects the answers.</summary>
/// <param name="state">The task.</param>
/// <param name="log">The task's events.</param>
/// <param name="save">Saves the task.</param>
internal sealed class QuestionBoard(TaskState state, RunLog log, Action save)
{
    /// <summary>Protects the questions. Some are found while the agent still writes.</summary>
    private readonly Lock _gate = new();

    /// <summary>The questions that are shown.</summary>
    private readonly List<(int Number, AgentQuestion[] Questions, Task<RunAnswer> Answer)> _shown = [];

    /// <summary>What has been asked in this turn. An agent often repeats its questions at the end.</summary>
    private readonly HashSet<string> _known = [with(StringComparer.OrdinalIgnoreCase)];

    /// <summary>How many messages waited when the last question appeared. They cannot be an answer to it.</summary>
    private int _earlier;

    /// <summary>Gets a value indicating whether the user has questions to answer, or has answered some that the orchestrator does not know about yet.</summary>
    public bool HasQuestions
    {
        get
        {
            lock (_gate)
            {
                return _shown.Count > 0;
            }
        }
    }

    /// <summary>Shows the questions again that were open when the host stopped.</summary>
    internal void Resume()
    {
        if (state.Questions.Count > 0)
        {
            Show([.. state.Questions]);
        }
    }

    /// <summary>Starts a new turn of the orchestrator.</summary>
    internal void StartTurn()
    {
        lock (_gate)
        {
            _known.Clear();
        }
    }

    /// <summary>Shows questions, except for those that the user already knows.</summary>
    /// <param name="questions">The questions.</param>
    internal void Add(AgentQuestion[] questions)
    {
        lock (_gate)
        {
            questions = Array.FindAll(questions, item => _known.Add(item.Text));
            if (questions.Length == 0)
            {
                return;
            }

            state.Questions.AddRange(questions);
            Show(questions);
        }

        save();
    }

    /// <summary>Waits for the answers. A message of the user counts as an answer to all questions.</summary>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>What the orchestrator has to know, or an empty string when the user does not want to answer.</returns>
    internal async Task<string> ReadAsync(CancellationToken cancellationToken)
    {
        (int Number, AgentQuestion[] Questions, Task<RunAnswer> Answer)[] shown;
        lock (_gate)
        {
            shown = [.. _shown];
            _shown.Clear();
        }

        var answers = Task.WhenAll(Array.ConvertAll(shown, static item => item.Answer));
        await WaitAsync(answers, cancellationToken).ConfigureAwait(false);
        foreach (var (number, _, answer) in shown)
        {
            if (!answer.IsCompleted)
            {
                log.Resolve(number, RunAnswer.Declined);
            }
        }

        var replies = await answers.WaitAsync(cancellationToken).ConfigureAwait(false);
        state.Questions.Clear();
        return Array.Exists(replies, static reply => reply.IsAllowed) ? Write(shown, replies) : string.Empty;
    }

    /// <summary>Writes the answers for the orchestrator.</summary>
    /// <param name="shown">The questions.</param>
    /// <param name="replies">The answers.</param>
    /// <returns>The text.</returns>
    private static string Write((int Number, AgentQuestion[] Questions, Task<RunAnswer> Answer)[] shown, RunAnswer[] replies)
    {
        var text = new StringBuilder("The user answers your questions:").AppendLine();
        for (var place = 0; place < shown.Length; place++)
        {
            for (var index = 0; index < shown[place].Questions.Length; index++)
            {
                var question = shown[place].Questions[index];
                var answer = replies[place].GetText(index);
                _ = text.Append("- ").Append(question.Title).AppendLine(question.Title.Length > 0 ? $": {question.Text}" : question.Text);
                _ = text.AppendLine(CultureInfo.InvariantCulture, $"  The user answers: {(answer.Length > 0 ? answer : "Nothing. See what else they write, or decide yourself.")}");
            }
        }

        return text.ToString();
    }

    /// <summary>Waits until each question has its answer, or the user writes a message instead.</summary>
    /// <param name="answers">The answers.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>A task that ends then.</returns>
    private async Task WaitAsync(Task answers, CancellationToken cancellationToken)
    {
        while (!answers.IsCompleted)
        {
            var next = state.Messages.Next;
            if (state.Messages.Waiting.Length > _earlier)
            {
                return;
            }

            _ = await Task.WhenAny(answers, next).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Shows questions on a card.</summary>
    /// <param name="questions">The questions.</param>
    private void Show(AgentQuestion[] questions)
    {
        _earlier = state.Messages.Waiting.Length;
        var answer = log.AskAsync(0, new(new("Question", questions[0].Text), questions), out var number);
        _shown.Add((number, questions, answer));
    }
}
