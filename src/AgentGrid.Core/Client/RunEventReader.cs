// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Client;

/// <summary>Decodes the events of runs.</summary>
internal static class RunEventReader
{
    /// <summary>Decodes an event and passes it on. Unknown events are ignored.</summary>
    /// <param name="kind">The kind of event.</param>
    /// <param name="payload">The encoded event.</param>
    /// <param name="observer">Receives the event.</param>
    internal static void Dispatch(MessageKind kind, ReadOnlySpan<byte> payload, IRunObserver observer)
    {
        if (kind is < MessageKind.RunPhase or > MessageKind.RunProgress)
        {
            return;
        }

        var reader = new WireReader(payload);
        var runId = reader.ReadGuid();
        var sequence = reader.ReadVarint();
        var lane = new LaneKey(runId, reader.ReadNumber());
        if (kind == MessageKind.RunProgress)
        {
            observer.OnProgress(lane, new(reader.ReadNumber(), reader.ReadNumber()));
        }
        else if ((kind == MessageKind.RunApproval && sequence == 0) || observer.Accept(runId, sequence))
        {
            DispatchNumbered(kind, lane, ref reader, observer);
        }
    }

    /// <summary>Decodes the rest of a numbered event.</summary>
    /// <param name="kind">The kind of event.</param>
    /// <param name="lane">The lane.</param>
    /// <param name="reader">The reader.</param>
    /// <param name="observer">Receives the event.</param>
    private static void DispatchNumbered(MessageKind kind, LaneKey lane, ref WireReader reader, IRunObserver observer)
    {
        switch (kind)
        {
            case MessageKind.RunPhase:
                {
                    observer.OnPhase(lane, new((RunPhase)reader.ReadNumber(), (RunFailure)reader.ReadNumber(), reader.ReadString()));
                    break;
                }

            case MessageKind.RunText:
                {
                    observer.OnText(lane, (OutputChannel)reader.ReadNumber(), reader.ReadUtf8());
                    break;
                }

            case MessageKind.RunActivity:
                {
                    observer.OnActivity(lane, ReadActivity(ref reader));
                    break;
                }

            case MessageKind.RunApproval:
                {
                    var number = reader.ReadNumber();
                    observer.OnApproval(lane, number, ReadQuestion(ref reader, number));
                    break;
                }

            case MessageKind.RunApprovalResolved:
                {
                    observer.OnApprovalResolved(lane, reader.ReadNumber(), WireCodec.ReadAnswer(ref reader));
                    break;
                }

            case MessageKind.RunSession:
                {
                    observer.OnSession(lane, reader.ReadString());
                    break;
                }

            case MessageKind.RunUsage:
                {
                    var input = reader.ReadInt64();
                    var output = reader.ReadInt64();
                    long? cached = reader.HasMore && reader.ReadBoolean() ? reader.ReadInt64() : null;
                    observer.OnUsage(lane, new(input, output, cached));
                    break;
                }

            case MessageKind.RunLane:
                {
                    observer.OnLane(lane, ReadLane(ref reader));
                    break;
                }

            default:
                break;
        }
    }

    /// <summary>Reads an optional provider clarification marker. Older workers always require user input.</summary>
    /// <param name="reader">The bounded approval event.</param>
    /// <param name="number">The approval or private memory request identifier.</param>
    /// <returns>The original question with any private fields or clarification metadata.</returns>
    private static RunQuestion ReadQuestion(ref WireReader reader, int number)
    {
        var question = new RunQuestion(new(reader.ReadString(), reader.ReadString()), WireCodec.ReadQuestions(ref reader));
        if (!reader.HasMore)
        {
            return question;
        }

        return number >= (1 << 30)
            ? question with { MemoryOperation = reader.ReadString(), MemoryText = reader.ReadString() }
            : question with { IsClarification = reader.ReadBoolean() };
    }

    /// <summary>Reads an assignment, including optional identity fields from updated nodes.</summary>
    /// <param name="reader">The bounded lane event.</param>
    /// <returns>The live or recorded assignment.</returns>
    private static LaneInfo ReadLane(ref WireReader reader)
    {
        var info = new LaneInfo(reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadString());
        return !reader.HasMore ? info : info with
        {
            WorkerLabel = reader.ReadString(),
            AssignmentId = reader.ReadString(),
            WorkerHostId = reader.ReadGuid(),
            InstallationId = reader.ReadString(),
        };
    }

    /// <summary>Reads the optional child or interactive reply after the legacy activity fields.</summary>
    /// <param name="reader">The activity frame.</param>
    /// <returns>The live or replayed update.</returns>
    /// <exception cref="InvalidDataException">The metadata is malformed.</exception>
    private static RunActivity ReadActivity(ref WireReader reader)
    {
        var activity = new RunActivity(reader.ReadString(), reader.ReadString());
        if (!reader.HasMore)
        {
            return activity;
        }

        try
        {
            var child = JsonSerializer.Deserialize(reader.ReadUtf8(), ControlJsonContext.Default.NativeChildEvent);
            if (child is null && reader.HasMore)
            {
                var reply = JsonSerializer.Deserialize(reader.ReadUtf8(), ControlJsonContext.Default.RunReply);
                return reply is null && reader.HasMore && activity.Title == RunActivity.TaskUsage
                    ? activity with { Samples = JsonSerializer.Deserialize(reader.ReadUtf8(), ControlJsonContext.Default.UsageSampleArray) }
                    : activity with { Reply = reply };
            }

            return child is { Id.Length: > 0 } ? activity with { Child = child } : activity;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Invalid activity metadata.", exception);
        }
    }
}
