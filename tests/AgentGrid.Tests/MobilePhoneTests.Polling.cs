// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Mobile;
using AgentGrid.Core.Security;
using AgentGrid.Mobile.Client;
using AgentGrid.Mobile.Views;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;

namespace AgentGrid.Tests;

/// <summary>Checks Master navigation while the phone is refreshing.</summary>
internal sealed partial class MobilePhoneTests
{
    /// <summary>A tap during a foreground poll interrupts it and keeps a stable identity on manual retry.</summary>
    /// <returns>The phone delivery checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LiveSendDuringPoll() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var task = new MobileTask(Guid.NewGuid(), "Foreground work", "Building", true, false);
        var requests = new List<MobileRequest>();
        var hold = false;
        using var session = new MobileSession(
            folder.Path,
            new byte[KeySize],
            static (_, _, _) => TestEndpointAsync(),
            (_, request, token) =>
            {
                if (hold)
                {
                    hold = false;
                    return HoldAsync(token);
                }

                if (request.Action == SteerAction)
                {
                    requests.Add(request);
                    if (requests.Count == 1)
                    {
                        throw new IOException("Lost confirmation");
                    }
                }

                return Task.FromResult(new MobileReply { Tasks = [task], Detail = new(task, "Answer", "current", [], []) });
            });
        await session.PairAsync(Ticket, PhoneName, default);
        using var view = new PhoneView(session);
        view.OpenTask(task.TaskId);
        hold = true;
        var window = new Window { Width = Width, Height = Height, Content = view };
        try
        {
            window.Show();
            var editor = FollowUpEditor(view);
            editor.Text = "Keep this instruction";
            Click(view, SendNow);
            await Wait.UntilAsync(() => requests.Count == 1 && !session.Online);
            await Assert.That(editor.Text).IsEqualTo("Keep this instruction");
            await Assert.That(session.Pending).IsEqualTo(0);
            Click(view, SendNow);
            await Wait.UntilAsync(() => string.IsNullOrEmpty(editor.Text));
            await Assert.That(requests[1].OrderId).IsEqualTo(requests[0].OrderId);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>The Master picker waits for a canceled poll or active refresh before exposing new actions.</summary>
    /// <param name="polling">Whether the in-flight request belongs to the automatic poll.</param>
    /// <returns>The picker and subsequent pairing checks.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task MasterPickerWaitsForRefresh(bool polling) => HeadlessApp.RunAsync(async () =>
    {
        const int port = 1234;
        const int masters = 2;
        const string addMaster = "Add Master";
        using var phone = new TestFolder();
        var refresh = new HeldPhoneRefresh();
        using var session = new MobileSession(
            phone.Path,
            new byte[KeySize],
            static (ticket, _, _) => Task.FromResult(new MobileEndpoint("127.0.0.1", port, "pin", Convert.ToHexString(new byte[KeySize]), ticket)),
            refresh.Send);
        await session.PairAsync(Ticket, PhoneName, default);
        await session.RefreshAsync(Guid.Empty, default);
        var code = PairingTicket.Create(["127.0.0.1"], port, "test-pin").ToString();
        using var view = new PhoneView(session, () => Task.FromResult<string?>(code)) { AllowLocalPairing = true };
        var window = new Window { Width = Width, Height = Height, Content = view };
        try
        {
            refresh.Blocked = polling;
            window.Show();
            window.UpdateLayout();
            if (!polling)
            {
                refresh.Blocked = true;
                Click(view, "Refresh tasks");
            }

            await refresh.Entered;
            Click(view, $"Master · 127.0.0.1:{port}");
            window.UpdateLayout();
            await Assert.That(HasLabel(view, addMaster)).IsFalse();
            refresh.Complete();
            await Wait.UntilAsync(() => HasLabel(view, addMaster));
            Click(view, addMaster);
            Click(view, "Scan QR code");
            Click(view, PairAction);
            await Wait.UntilAsync(() => session.Tasks is [{ Title: "Second Master task" }]);
            await Assert.That(session.Masters.Length).IsEqualTo(masters);
        }
        finally
        {
            refresh.Complete();
            window.Close();
        }
    });

    /// <summary>Models a background request interrupted by a send.</summary>
    /// <param name="token">The automatic refresh token.</param>
    /// <returns>An empty reply if the request was allowed to finish.</returns>
    private static async Task<MobileReply> HoldAsync(CancellationToken token)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, token);
        return new();
    }

    /// <summary>Holds one phone refresh until the test releases it, including cancellation cleanup.</summary>
    private sealed class HeldPhoneRefresh
    {
        /// <summary>The request entry signal.</summary>
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>The transport cleanup signal.</summary>
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>The first Master's task.</summary>
        private readonly MobileTask _first = new(Guid.NewGuid(), "First Master task", "Working", true, false);

        /// <summary>The second Master's task.</summary>
        private readonly MobileTask _second = new(Guid.NewGuid(), "Second Master task", "Working", true, false);

        /// <summary>Gets the request entry signal.</summary>
        internal Task Entered => _entered.Task;

        /// <summary>Gets or sets whether the next request waits for transport cleanup.</summary>
        internal bool Blocked { get; set; }

        /// <summary>Completes transport cleanup and lets subsequent requests finish immediately.</summary>
        internal void Complete()
        {
            Blocked = false;
            _ = _release.TrySetResult();
        }

        /// <summary>Returns the selected Master's task or waits at the transport barrier.</summary>
        /// <param name="endpoint">Selected Master.</param>
        /// <param name="request">Authenticated request.</param>
        /// <param name="token">View cancellation.</param>
        /// <returns>The selected task after transport cleanup.</returns>
        /// <exception cref="InvalidOperationException">The view sent an unexpected request.</exception>
        internal async Task<MobileReply> Send(MobileEndpoint endpoint, MobileRequest request, CancellationToken token)
        {
            if (request.Action != "list")
            {
                throw new InvalidOperationException("Expected a task list request.");
            }

            if (Blocked)
            {
                _entered.SetResult();
                await _release.Task;
            }

            token.ThrowIfCancellationRequested();
            return new() { Tasks = [endpoint.DeviceId == Ticket ? _first : _second] };
        }
    }
}
