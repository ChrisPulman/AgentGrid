// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Asks Claude Code what it offers.</summary>
/// <param name="process">The agent.</param>
internal sealed class ClaudeProbe(AgentProcess process)
{
    /// <summary>The name of the choice that stands for a model with a name of its own.</summary>
    private const string DefaultChoice = "default";

    /// <summary>What to do when the user is not signed in.</summary>
    private const string SignInHint = "Sign in to Claude on this node first. Open a terminal there and run: claude auth login";

    /// <summary>The usual time for the answer about a single model.</summary>
    private static readonly TimeSpan UsualPatience = TimeSpan.FromSeconds(10);

    /// <summary>How long all questions about single models may take. The host gives up a whole agent only after a multiple of this.</summary>
    private static readonly TimeSpan LongestDetails = TimeSpan.FromSeconds(20);

    /// <summary>Gets how long the agent may think about a question about a single model. The list has all models without the answers.</summary>
    public TimeSpan DetailPatience { get; init; } = UsualPatience;

    /// <summary>Gets the content of the current answer.</summary>
    private JsonCursor Answer => new JsonCursor(process.Line.Span)[JsonNames.Response][JsonNames.Response];

    /// <summary>Gets the settings in the current answer.</summary>
    private JsonCursor Applied => Answer["applied"u8];

    /// <summary>Asks for everything.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="version">The version.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The description, or <see langword="null"/> when the agent has stopped.</returns>
    internal async Task<AgentInstallation?> ReadAsync(AgentSpec agent, string version, CancellationToken cancellationToken)
    {
        await ClaudeRequests.InitializeAsync(process, string.Empty, cancellationToken).ConfigureAwait(false);
        if (!await WaitAsync(ClaudeRequests.InitializeId, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var response = new JsonCursor(process.Line.Span)[JsonNames.Response];
        if (response[JsonNames.Subtype].Is(JsonNames.Error))
        {
            return new(agent.Id, agent.Kind, agent.Name, version, response[JsonNames.Error].GetString(), [], default);
        }

        var problem = Answer["account"u8]["tokenSource"u8].Is("none"u8) ? SignInHint : string.Empty;
        var skills = ToolLists.ReadSkills(Answer["commands"u8]);
        var commands = ToolLists.ReadSkills(Answer["commands"u8], commands: true);
        var models = ReadModels(Answer["models"u8]);
        var isComplete = await AddDetailsAsync(models, cancellationToken).ConfigureAwait(false);
        var usage = isComplete && problem.Length == 0 ? await AskUsageAsync(cancellationToken).ConfigureAwait(false) : null;
        return new(agent.Id, agent.Kind, agent.Name, version, problem, models, default) { Commands = commands, Skills = skills, IsPartial = !isComplete, Usage = usage ?? [] };
    }

    /// <summary>Starts the agent only to ask how much of the limits of the account is used.</summary>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>The limits, or null when the agent does not say them.</returns>
    internal async Task<UsageWindow[]?> ReadUsageAsync(CancellationToken cancellationToken)
    {
        await ClaudeRequests.InitializeAsync(process, string.Empty, cancellationToken).ConfigureAwait(false);
        return await WaitAsync(ClaudeRequests.InitializeId, cancellationToken).ConfigureAwait(false) ? await AskUsageAsync(cancellationToken).ConfigureAwait(false) : null;
    }

    /// <summary>Reads the models.</summary>
    /// <param name="list">A cursor on the list.</param>
    /// <returns>The models.</returns>
    private static ModelInfo[] ReadModels(JsonCursor list)
    {
        var models = new List<ModelInfo>();
        while (list.MoveNext(out var model))
        {
            var id = model["value"u8].GetString();
            var efforts = JsonLists.ReadStrings(model["supportedEffortLevels"u8]);
            models.Add(new(id, model["displayName"u8].GetString(), model["description"u8].GetString(), id == DefaultChoice, efforts) { FullId = model["resolvedModel"u8].GetString() });
        }

        // The first entry is usually another name for one of the others. The user gets it by leaving the choice to the agent.
        if (models is [{ Id: DefaultChoice, FullId.Length: > 0 } first, ..] && models.FindLastIndex(model => model.FullId == first.FullId) > 0)
        {
            models.RemoveAt(0);
        }

        return [.. models];
    }

    /// <summary>Adds what only the settings of each model show. A version that cannot answer leaves the list as it is.</summary>
    /// <param name="models">The models.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns><see langword="false"/> when the agent was too slow to answer everything.</returns>
    private async Task<bool> AddDetailsAsync(ModelInfo[] models, CancellationToken cancellationToken)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        end.CancelAfter(LongestDetails);
        try
        {
            if (!await AskAsync(string.Empty, end.Token).ConfigureAwait(false))
            {
                return true;
            }

            var own = Array.FindIndex(models, model => Applied["model"u8].Is(Encoding.UTF8.GetBytes(model.FullId)));
            for (var index = 0; own >= 0 && index < models.Length; index++)
            {
                models[index] = models[index] with { IsDefault = index == own };
            }

            for (var index = 0; index < models.Length && await AskAsync(models[index].Id, end.Token).ConfigureAwait(false); index++)
            {
                if (!Applied["model"u8].Is(Encoding.UTF8.GetBytes(models[index].FullId)))
                {
                    // The agent did not accept the model, so these are the settings of another one.
                    continue;
                }

                models[index] = models[index] with
                {
                    DefaultEffort = Applied["effort"u8].GetString(),
                    HasUltracode = Applied["ultracodeAvailable"u8].Token == JsonTokenType.True,
                };
            }
        }
        catch (Exception exception) when (exception is IOException || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // The agent is too slow or has stopped. What it has said so far is right.
            System.Diagnostics.Debug.WriteLine(exception.Message);
            return false;
        }

        return true;
    }

    /// <summary>Asks how much of the limits of the account is used.</summary>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>The limits, or null when the agent does not say them.</returns>
    private async Task<UsageWindow[]?> AskUsageAsync(CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(DetailPatience);
        try
        {
            await ClaudeRequests.AskUsageAsync(process, deadline.Token).ConfigureAwait(false);
            return await WaitAsync(ClaudeRequests.UsageId, deadline.Token).ConfigureAwait(false) ? UsageReader.ReadClaude(Answer["rate_limits"u8]) : null;
        }
        catch (Exception exception) when (exception is IOException || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // The usage is only for the user to see, so the agent can work without it.
            System.Diagnostics.Debug.WriteLine(exception.Message);
            return null;
        }
    }

    /// <summary>Asks for the settings a model gets.</summary>
    /// <param name="model">The model, or an empty string for the one the agent chooses by itself.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>Whether the agent has answered.</returns>
    private async Task<bool> AskAsync(string model, CancellationToken cancellationToken)
    {
        // Each answer gets the full time, because a busy computer needs seconds for the first ones.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(DetailPatience);
        if (model.Length > 0)
        {
            await ClaudeRequests.ChooseModelAsync(process, model, deadline.Token).ConfigureAwait(false);
        }

        await ClaudeRequests.AskSettingsAsync(process, deadline.Token).ConfigureAwait(false);
        return await WaitAsync(ClaudeRequests.SettingsId, deadline.Token).ConfigureAwait(false) && Applied.Exists;
    }

    /// <summary>Waits for an answer.</summary>
    /// <param name="id">The question.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns><see langword="false"/> when the agent has stopped.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private async Task<bool> WaitAsync(string id, CancellationToken cancellationToken)
    {
        var name = Encoding.UTF8.GetBytes(id);
        while (await process.ReadMessageAsync(cancellationToken).ConfigureAwait(false))
        {
            var root = new JsonCursor(process.Line.Span);
            if (root[JsonNames.Type].Is(JsonNames.ControlResponse) && root[JsonNames.Response][JsonNames.RequestId].Is(name))
            {
                return true;
            }
        }

        return false;
    }
}
