// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks that steering files reach the leader and remain part of saved tasks.</summary>
internal sealed class AttachmentSteeringTests
{
    /// <summary>The image format.</summary>
    private const string MediaType = "image/png";

    /// <summary>The steering message.</summary>
    private const string Message = "Use this image";

    /// <summary>The pending message expected after restoring a task.</summary>
    private static readonly string[] _messages = [Message];

    /// <summary>A new file with the same name as an initial file gets its own content and safe path.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RunningTurnReceivesSteeringFile()
    {
        await using var grid = await TestGrid.StartAsync("Studio");
        var master = grid.Masters[0];
        var driver = grid.Nodes[0].Driver;
        var initial = "old image"u8.ToArray();
        var content = "new image"u8.ToArray();
        var initialHash = Convert.ToHexStringLower(SHA256.HashData(initial));
        var hash = Convert.ToHexStringLower(SHA256.HashData(content));
        await using (var stream = new MemoryStream(initial))
        {
            await HostCalls.UploadAsync(master.Link, initialHash, stream, CancellationToken.None);
        }

        await using (var stream = new MemoryStream(content))
        {
            await HostCalls.UploadAsync(master.Link, hash, stream, CancellationToken.None);
        }

        driver.IsStuck = true;
        var request = grid.Create("Paint it", [0], []) with { Attachments = [new(initialHash, "../picture.png", MediaType, initial.Length)] };
        _ = master.Link.StartTask(request);
        await Wait.UntilAsync(() => driver.Requests.Count == 1);
        driver.IsStuck = false;
        master.Link.Tell(request.TaskId, Message, [new(hash, "../picture.png", MediaType, content.Length)]);
        await master.ReachAsync(request.TaskId, RunPhase.Completed);
        const int expectedCount = 2;
        RunRequest[] turns = [.. driver.Requests];
        await Assert.That(turns.Length).IsEqualTo(expectedCount);
        var steered = turns[^1];
        await Assert.That(steered.Prompt).Contains(Message);
        await Assert.That(steered.Attachments.Length).IsEqualTo(expectedCount);
        await Assert.That(steered.Attachments[0].Hash).IsEqualTo(initialHash);
        await Assert.That(steered.Attachments[^1].Hash).IsEqualTo(hash);
        await Assert.That(Path.GetFileName(turns[0].Files[0])).IsEqualTo("picture.png");
        await Assert.That(Path.GetFileName(steered.Files[^1])).IsEqualTo("2-picture.png");
        await Assert.That(steered.Files[^1]).StartsWith(grid.Nodes[0].Folder);
        await Assert.That(steered.Files[^1]).IsNotEqualTo(turns[0].Files[0]);
        await Assert.That((await File.ReadAllBytesAsync(steered.Files[^1])).AsSpan().SequenceEqual(content)).IsTrue();
        await Assert.That((await File.ReadAllBytesAsync(turns[0].Files[0])).AsSpan().SequenceEqual(initial)).IsTrue();
    }

    /// <summary>Both attachment metadata and pending message survive state serialization.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SteeringFileSurvivesSavedState()
    {
        const int ContentSize = 3;
        var attachment = new Attachment(Convert.ToHexString(SHA256.HashData("abc"u8)), "image.png", MediaType, ContentSize);
        var state = new TaskState { Request = new(Guid.NewGuid(), "Paint", [], [], string.Empty, string.Empty), SteeringAttachments = [attachment] };
        _ = state.Messages.Add(Message);
        var restored = JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(state, EngineJsonContext.Default.TaskState), EngineJsonContext.Default.TaskState)!;
        await Assert.That(restored.SteeringAttachments).IsEquivalentTo(new[] { attachment });
        await Assert.That(restored.Messages.Take()).IsEquivalentTo(_messages);
    }
}
