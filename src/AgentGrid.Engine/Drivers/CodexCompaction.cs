// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Compacts only the exact resumed conversation and requires a matching completion.</summary>
internal static class CodexCompaction
{
    /// <summary>The provider command.</summary>
    internal const string Name = "compact";

    /// <summary>Identifier for this process's compaction request.</summary>
    private const int Request = 3;

    /// <summary>Requests native compaction without sending a chat prompt.</summary>
    /// <param name="process">Open provider connection.</param>
    /// <param name="request">Requested session.</param>
    /// <param name="thread">Actual resumed session.</param>
    /// <param name="sink">Progress receiver.</param>
    /// <param name="token">Ends the operation.</param>
    /// <returns>Provider outcome.</returns>
    internal static async Task<RunOutcome> RunAsync(AgentProcess process, RunRequest request, string thread, IRunSink sink, CancellationToken token)
    {
        if (request.SessionId != thread || request.Prompt != "/compact" || request.Attachments.Length > 0)
        {
            return RunOutcome.Failure("Compaction requires the original Codex conversation without arguments or attachments.");
        }

        sink.Session(thread);
        sink.Started();
        await process.WriteAsync(
            thread,
            static (writer, session) =>
            {
                writer.WriteNumber(JsonNames.Id, Request);
                writer.WriteString(JsonNames.Method, "thread/compact/start");
                writer.WriteStartObject(JsonNames.Params);
                writer.WriteString("threadId", session);
                writer.WriteEndObject();
            },
            token).ConfigureAwait(false);
        return await ObserveAsync(process, thread, sink, token).ConfigureAwait(false);
    }

    /// <summary>Follows the provider messages for this session.</summary>
    /// <param name="process">Provider connection.</param>
    /// <param name="thread">Resumed conversation.</param>
    /// <param name="sink">Progress receiver.</param>
    /// <param name="token">Ends the operation.</param>
    /// <returns>Final outcome.</returns>
    private static async Task<RunOutcome> ObserveAsync(AgentProcess process, string thread, IRunSink sink, CancellationToken token)
    {
        var accepted = false;
        var item = string.Empty;
        while (await process.ReadMessageAsync(token).ConfigureAwait(false))
        {
            var root = new JsonCursor(process.Line.Span);
            if (root[JsonNames.Id].GetInt64() == Request && !root[JsonNames.Method].Exists)
            {
                if (root[JsonNames.Error].Exists)
                {
                    return RunOutcome.Failure("Codex declined compaction for this session.");
                }

                accepted = root[JsonNames.Result].Exists;
                continue;
            }

            var data = root[JsonNames.Params];
            if (data["threadId"u8].GetString() != thread)
            {
                continue;
            }

            var method = root[JsonNames.Method];
            if (method.Is("item/completed"u8) && data["item"u8][JsonNames.Type].Is("contextCompaction"u8))
            {
                item = data["turnId"u8].GetString();
            }
            else if (method.Is("turn/completed"u8))
            {
                return Finish(data["turn"u8], item, accepted, sink);
            }
        }

        return RunOutcome.Failure("Codex ended without confirming compaction.");
    }

    /// <summary>Verifies both the operation and its terminal turn.</summary>
    /// <param name="turn">Completed turn.</param>
    /// <param name="item">Turn associated with the compaction item.</param>
    /// <param name="accepted">Whether the request was accepted.</param>
    /// <param name="sink">Progress receiver.</param>
    /// <returns>Final outcome.</returns>
    private static RunOutcome Finish(JsonCursor turn, string item, bool accepted, IRunSink sink)
    {
        if (!accepted || item.Length == 0 || turn[JsonNames.Id].GetString() != item || !turn[JsonNames.Status].Is("completed"u8))
        {
            return RunOutcome.Failure("Codex did not confirm a completed compaction for this turn.");
        }

        sink.Text(OutputChannel.Answer, "Codex compacted this conversation. You can continue in the same session."u8);
        return RunOutcome.Success;
    }
}
