// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Nodes;
using AgentGrid.App.ViewModels;
using AgentGrid.Core;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Browser;
using AgentGrid.Engine.Projects;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace AgentGrid.App.Views;

/// <summary>Displays a manually started, disposable offline preview with trusted controls outside the content.</summary>
internal sealed partial class ReplyView : UserControl
{
    /// <summary>Maximum concurrent offline browsers.</summary>
    private const int Capacity = 2;

    /// <summary>Bounds the lifetime of a live application.</summary>
    private const int LifetimeMinutes = 5;

    /// <summary>Bounds protocol delays from a stalled frame.</summary>
    private const int CommandSeconds = 5;

    /// <summary>Maximum input backlog.</summary>
    private const int InputLimit = 32;

    /// <summary>Initial host warning.</summary>
    private const string Warning = "Offline preview. Never enter secrets. Only AgentGrid dialogs can grant access.";

    /// <summary>Desktop-wide resource ceiling.</summary>
    private static readonly Dictionary<CancellationTokenSource, Task> _running = [];

    /// <summary>Events sent to this browser only.</summary>
    private readonly Queue<(string Method, JsonObject Data)> _input = new();

    /// <summary>Stops the current preview on close, reuse or detachment.</summary>
    private CancellationTokenSource? _stop;

    /// <summary>Initializes a new instance of the <see cref="ReplyView"/> class.</summary>
    public ReplyView()
    {
        InitializeComponent();
        Toggle.Click += OnToggle;
        CloseLive.Click += OnToggle;
        DetachedFromVisualTree += (_, _) => Stop();
        DataContextChanged += (_, _) => Stop();
        Screen.Mouse = data => Enqueue("Input.dispatchMouseEvent", data);
        Screen.Key = data => Enqueue("Input.dispatchKeyEvent", data);
        Screen.Insert = value => Enqueue("Input.insertText", new() { ["text"] = value });
    }

    /// <summary>Waits for disposable browser processes and profiles before the UI dispatcher exits.</summary>
    /// <returns>Completion of all open previews.</returns>
    internal static Task CloseAllAsync()
    {
        var pending = new List<Task>(_running.Values);
        foreach (var source in _running.Keys)
        {
            pending.Add(source.CancelAsync());
        }

        return Task.WhenAll(pending);
    }

    /// <summary>Correlates an authorized reply or builds a matching denial without reflecting arbitrary request fields.</summary>
    /// <param name="request">The broker request.</param>
    /// <param name="answer">The reviewed server message or empty denial.</param>
    /// <returns>A correlated JSON-RPC response.</returns>
    private static string Correlate(string request, string answer)
    {
        const int denied = -32_001;
        const string identifier = "id";
        var id = JsonNode.Parse(request)?[identifier];
        if (answer.Length > 0 && JsonNode.DeepEquals(id, JsonNode.Parse(answer)?[identifier]))
        {
            return answer;
        }

        JsonObject reason = new() { ["code"] = denied, ["message"] = "Request denied." };
        JsonObject response = new() { ["jsonrpc"] = "2.0", [identifier] = id?.DeepClone(), ["error"] = reason };
        return response.ToJsonString();
    }

    /// <summary>Bounds input and excludes browser and clipboard shortcuts.</summary>
    /// <param name="method">Canvas event type.</param>
    /// <param name="data">Canvas-generated event.</param>
    private void Enqueue(string method, JsonObject data)
    {
        const int maximumText = 256;
        if (_stop is null || _input.Count >= InputLimit || data["modifiers"]?.GetValue<int>() is > 0
            || data["button"]?.GetValue<string>() is "right" or "middle" || data["text"]?.GetValue<string>().Length > maximumText)
        {
            return;
        }

        _input.Enqueue((method, data));
    }

    /// <summary>Stops the preview without retaining old pixels on a recycled transcript row.</summary>
    private void Stop()
    {
        _stop?.Cancel();
        Surface.IsVisible = false;
        Screen.Clear();
        _input.Clear();
    }

    /// <summary>Starts or stops a bounded preview after explicit user input.</summary>
    /// <param name="sender">The open or close button.</param>
    /// <param name="args">The button event.</param>
    private async void OnToggle(object? sender, RoutedEventArgs args)
    {
        if (_stop is not null)
        {
            Stop();
            return;
        }

        if (DataContext is not ReplyContent reply || _running.Count >= Capacity)
        {
            Notice.Text = "Close another interactive reply before opening this one.";
            return;
        }

        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(LifetimeMinutes));
        _stop = stop;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _running.Add(stop, finished.Task);
        ButtonPresentation.Set(Toggle, "Close preview", "Glyph-eye-off");
        Notice.Text = "Starting an isolated offline preview…";
        try
        {
            await RunAsync(reply, stop.Token);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            Notice.Text = Warning;
        }
        catch (Exception)
        {
            Notice.Text = "Preview unavailable. Check that Chrome, Edge or Chromium is installed, or use the text alternative.";
        }
        finally
        {
            _ = _running.Remove(stop);
            finished.SetResult();
            _stop = null;
            Stop();
            Alternative.IsExpanded = true;
            ButtonPresentation.Set(Toggle, "Open preview", "Glyph-eye");
        }
    }

    /// <summary>Ensures the fresh browser and profile are destroyed after use.</summary>
    /// <param name="reply">The transcript content.</param>
    /// <param name="token">Preview lifetime.</param>
    /// <returns>Completion of the browser lifecycle.</returns>
    private async Task RunAsync(ReplyContent reply, CancellationToken token)
    {
        var id = Guid.NewGuid().ToString("N");
        var folder = Path.Combine(AgentGridPaths.Master, "reply-previews", id);
        PrivateFile.CreateFolder(folder);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(folder, ".agentgrid-profile"), id, token);
            await using var session = new BrowserSession { Offline = true };
            await session.StartAsync(BrowserProcess.Discover(), folder, token);
            using var startup = CancellationTokenSource.CreateLinkedTokenSource(token);
            startup.CancelAfter(TimeSpan.FromSeconds(CommandSeconds));
            var tab = await session.OpenReplyAsync(reply.Html, reply.Result, reply.Server.Length > 0, startup.Token);
            token.ThrowIfCancellationRequested();
            Alternative.IsExpanded = false;
            Notice.Text = Warning;
            await RenderAsync(session, tab, reply, token);
        }
        finally
        {
            await Task.Run(() => Workspaces.DeleteFolder(new(folder)), CancellationToken.None);
        }
    }

    /// <summary>Delivers only bounded local input, pixels and reviewed broker replies.</summary>
    /// <param name="session">The isolated browser.</param>
    /// <param name="tab">The owned tab.</param>
    /// <param name="reply">The immutable reply context.</param>
    /// <param name="token">Preview lifetime.</param>
    /// <returns>Completion on cancellation or renderer failure.</returns>
    private async Task RenderAsync(BrowserSession session, BrowserTab tab, ReplyContent reply, CancellationToken token)
    {
        const int delayMilliseconds = 160;
        const int requestLimit = 8;
        var remaining = requestLimit;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(delayMilliseconds));
        while (await timer.WaitForNextTickAsync(token))
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(CommandSeconds));
            while (_input.TryDequeue(out var input))
            {
                await session.InputAsync(tab, input.Method, input.Data, deadline.Token);
            }

            var jpeg = await session.CaptureAsync(tab, deadline.Token);
            token.ThrowIfCancellationRequested();
            Screen.Present(jpeg, BrowserSession.ReplyWidth, BrowserSession.ReplyHeight);
            Surface.IsVisible = true;
            var request = await session.PendingReplyAsync(tab, deadline.Token);
            if (request.Length == 0)
            {
                continue;
            }

            if (remaining == 0)
            {
                Notice.Text = "Tool request limit reached. Reopen the preview to start another session.";
                return;
            }

            remaining--;
            var response = await ReviewAsync(reply, request, token);
            using var send = CancellationTokenSource.CreateLinkedTokenSource(token);
            send.CancelAfter(TimeSpan.FromSeconds(CommandSeconds));
            await session.AnswerReplyAsync(tab, Correlate(request, response), send.Token);
        }
    }

    /// <summary>Routes an explicit tool request only to native review for the current task.</summary>
    /// <param name="reply">The originating tool response.</param>
    /// <param name="request">The proposed invocation.</param>
    /// <param name="token">Preview lifetime.</param>
    /// <returns>The reviewed result, or empty on denial.</returns>
    private async Task<string> ReviewAsync(ReplyContent reply, string request, CancellationToken token) =>
        reply.Server.Length == 0 || !ReferenceEquals(DataContext, reply)
            || TopLevel.GetTopLevel(this) is not Window { DataContext: MainViewModel main } owner
            || this.FindAncestorOfType<ThreadView>()?.DataContext is not ThreadViewModel { Project: { } project } thread
            || !ReferenceEquals(main.Selected, thread)
            ? string.Empty
            : await ReplyPermissionWindow.ReviewAsync(owner, main, project, reply.Server, request, token);
}
