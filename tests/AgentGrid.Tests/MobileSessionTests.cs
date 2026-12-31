// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using AgentGrid.Core.Mobile;
using AgentGrid.Mobile.Client;

namespace AgentGrid.Tests;

/// <summary>Durable queue and revocation checks for the phone client.</summary>
internal sealed class MobileSessionTests
{
    /// <summary>The encryption key length.</summary>
    private const int KeySize = 32;

    /// <summary>The number of queued follow-ups.</summary>
    private const int QueueCount = 2;

    /// <summary>The fake transport port.</summary>
    private const int Port = 1234;

    /// <summary>The test device name.</summary>
    private const string Phone = "phone";

    /// <summary>The fake pairing ticket.</summary>
    private const string Ticket = "ticket";

    /// <summary>The encrypted state filename.</summary>
    private const string StateFile = "session.bin";

    /// <summary>The randomly generated test credential.</summary>
    private static readonly string _credential = Convert.ToHexString(RandomNumberGenerator.GetBytes(KeySize));

    /// <summary>A read-only pairing cannot accumulate undeliverable messages after a restart.</summary>
    /// <returns>The encrypted snapshot and offline outbox checks.</returns>
    [Test]
    internal async Task ReadOnlyOffline()
    {
        using var folder = new Fakes.TestFolder();
        var key = RandomNumberGenerator.GetBytes(KeySize);
        using (var session = new MobileSession(folder.Path, key, Pair, static (_, _, _) => Task.FromResult(new MobileReply { Grants = new(false, false, false, false) })))
        {
            await session.PairAsync(Ticket, Phone, default);
            await session.RefreshAsync(Guid.Empty, default);
        }

        using var offline = new MobileSession(folder.Path, key);
        await Assert.That(offline.Online).IsFalse();
        await Assert.That(offline.Grants?.MayQueue).IsFalse();
        await Assert.That(async () => await offline.SaveFollowUpAsync(Guid.NewGuid(), "Offline", default)).Throws<InvalidOperationException>();
        await Assert.That(offline.Pending).IsEqualTo(0);
    }

    /// <summary>Identical network snapshots avoid rewriting encrypted state and rescanning files.</summary>
    /// <returns>The cache and request checks.</returns>
    [Test]
    internal async Task UnchangedConversationPoll()
    {
        using var folder = new Fakes.TestFolder();
        var task = new MobileTask(Guid.NewGuid(), "Review", "Working", true, false);
        var answer = "First";
        var scans = 0;
        var lists = 0;
        using var session = new MobileSession(folder.Path, new byte[KeySize], Pair, (_, request, _) =>
        {
            if (request.Action == "list")
            {
                lists++;
                return Task.FromResult(new MobileReply { Tasks = [task with { }] });
            }

            if (!request.SkipFiles)
            {
                scans++;
            }

            MobileQuestion question = new("Review", "Choose", false, ["Yes", "No"]);
            return Task.FromResult(new MobileReply { Detail = new(task, answer, "revision", [question], request.SkipFiles ? [] : ["test.cs"]) });
        });
        await session.PairAsync(Ticket, Phone, default);
        await session.RefreshAsync(task.TaskId, default);
        var path = Path.Combine(folder.Path, StateFile);
        var original = await File.ReadAllBytesAsync(path);
        var cached = session.Detail;
        const int polls = 100;
        for (var index = 0; index < polls; index++)
        {
            await session.RefreshAsync(task.TaskId, true, default);
        }

        await Assert.That(session.Detail).IsSameReferenceAs(cached);
        await Assert.That((await File.ReadAllBytesAsync(path)).AsSpan().SequenceEqual(original)).IsTrue();
        await Assert.That(scans).IsEqualTo(1);
        await Assert.That(lists).IsEqualTo(1);
        answer = "Next";
        await session.RefreshAsync(task.TaskId, true, default);
        await Assert.That(session.Detail!.Answer).IsEqualTo(answer);
        await Assert.That(session.Detail.Files).Contains("test.cs");
        await Assert.That((await File.ReadAllBytesAsync(path)).AsSpan().SequenceEqual(original)).IsFalse();
    }

    /// <summary>Offline retries preserve order and submission identifiers across restart.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task OfflineQueueSurvivesRestartAndDrainsInOrder()
    {
        var folder = NewFolder();
        var key = RandomNumberGenerator.GetBytes(KeySize);
        var received = new List<Guid>();
        var online = false;
        Task<MobileReply> Send(MobileEndpoint _, MobileRequest request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (request.Action == "queue")
            {
                received.Add(request.OrderId);
            }

            return online ? Task.FromResult(new MobileReply()) : Task.FromException<MobileReply>(new IOException("Offline"));
        }

        try
        {
            using (var session = new MobileSession(folder, key, Pair, Send))
            {
                await session.PairAsync(Ticket, Phone, default);
                await session.SaveFollowUpAsync(Guid.NewGuid(), "private-follow-up", default);
                await session.RefreshAsync(Guid.Empty, default);
                await session.SaveFollowUpAsync(Guid.NewGuid(), "second-follow-up", default);
                await session.RefreshAsync(Guid.Empty, default);
                await Assert.That(session.Pending).IsEqualTo(QueueCount);
                await Assert.That(session.Online).IsFalse();
            }

            var encrypted = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(Path.Combine(folder, StateFile)));
            await Assert.That(encrypted.Contains("private-follow-up", StringComparison.Ordinal)).IsFalse();
            await Assert.That(encrypted.Contains(_credential, StringComparison.Ordinal)).IsFalse();
            using var restored = new MobileSession(folder, key, Pair, Send);
            await Assert.That(restored.Pending).IsEqualTo(QueueCount);
            online = true;
            await restored.RefreshAsync(Guid.Empty, default);
            await Assert.That(restored.Pending).IsEqualTo(0);
            await Assert.That(received[0]).IsEqualTo(received[1]);
            await Assert.That(received[0]).IsEqualTo(received[2]);
            await Assert.That(received[3] == received[0]).IsFalse();
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    /// <summary>A local save failure leaves the draft with its caller and reports no delivery.</summary>
    /// <returns>The failed persistence checks.</returns>
    [Test]
    internal async Task FailedSaveDoesNotReportOfflineSuccess()
    {
        using var folder = new Fakes.TestFolder();
        var storage = Path.Combine(folder.Path, "cache");
        using var session = new MobileSession(storage, RandomNumberGenerator.GetBytes(KeySize), Pair, static (_, _, _) => throw new InvalidOperationException("Unexpected network call."));
        await session.PairAsync(Ticket, Phone, default);
        Directory.Move(storage, Path.Combine(folder.Path, "moved"));
        await Assert.That(async () => await session.SaveFollowUpAsync(Guid.NewGuid(), "Keep this draft", default)).Throws<InvalidOperationException>();
        await Assert.That(session.Online).IsTrue();
        await Assert.That(session.Pending).IsEqualTo(0);
    }

    /// <summary>A revoked credential clears durable cache and pending follow-ups.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task RevocationClearsAllState()
    {
        var folder = NewFolder();
        try
        {
            using var session = new MobileSession(folder, RandomNumberGenerator.GetBytes(KeySize), Pair, static (_, _, _) => Task.FromException<MobileReply>(new AuthenticationException("Revoked")));
            await session.PairAsync(Ticket, Phone, default);
            await Assert.That(async () => await session.RefreshAsync(Guid.Empty, default)).Throws<AuthenticationException>();
            await Assert.That(session.Paired).IsFalse();
            await Assert.That(session.Pending).IsEqualTo(0);
            await Assert.That(File.Exists(Path.Combine(folder, StateFile))).IsFalse();
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Forgetting a device prevents a late response from restoring its cache.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task ForgetRejectsInFlightResponse()
    {
        var folder = NewFolder();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<MobileReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            using var session = new MobileSession(folder, RandomNumberGenerator.GetBytes(KeySize), Pair, (_, _, _) =>
            {
                entered.SetResult();
                return response.Task;
            });
            await session.PairAsync(Ticket, Phone, default);
            var refresh = session.RefreshAsync(Guid.Empty, default);
            await entered.Task;
            session.Forget();
            response.SetResult(new());
            await Assert.That(async () => await refresh).Throws<OperationCanceledException>();
            await Assert.That(session.Paired).IsFalse();
            await Assert.That(File.Exists(Path.Combine(folder, StateFile))).IsFalse();
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Provides an endpoint without a network dependency.</summary>
    /// <param name="ticket">The test ticket.</param>
    /// <param name="name">The test device name.</param>
    /// <param name="token">Cancellation token.</param>
    /// <returns>The paired endpoint.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<MobileEndpoint> Pair(string ticket, string name, CancellationToken token) => Task.FromResult(new MobileEndpoint("localhost", Port, "fingerprint", _credential, Phone));

    /// <summary>Creates a unique private test folder path.</summary>
    /// <returns>The test folder path.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string NewFolder() => Path.Combine(Path.GetTempPath(), $"agentgrid-mobile-{Guid.NewGuid():N}");
}
