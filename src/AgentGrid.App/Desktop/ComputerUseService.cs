// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.App.Desktop;

/// <summary>Keeps opaque browser target IDs and exact URLs private to one local review.</summary>
/// <param name="browserPort">Local Chromium debugging port or zero for native windows.</param>
internal sealed class ComputerUseService(int browserPort = 0) : IDesktopService
{
    /// <summary>Target bindings for the selected debugging endpoint.</summary>
    private readonly Dictionary<DesktopTarget, (string Id, string Url)> _tabs = [];

    /// <summary>Only objects selected from the latest listing may be captured.</summary>
    private readonly HashSet<DesktopTarget> _listed = [with(ReferenceEqualityComparer.Instance)];

    /// <summary>One reviewed action, consumed before dispatch.</summary>
    private DesktopCapture? _review;

    /// <summary>Gets whether the Master includes the testing server.</summary>
    internal static bool IsInstalled => ComputerUseBundle.IsInstalled;

    /// <inheritdoc/>
    public async Task<DesktopTarget[]> ListAsync(CancellationToken token)
    {
        Volatile.Write(ref _review, null);
        _tabs.Clear();
        _listed.Clear();
        var result = await ComputerUsePipe.CallAsync(browserPort == 0 ? "testing_windows" : "testing_tabs", WritePort, token).ConfigureAwait(false);
        var targets = new List<DesktopTarget>();
        foreach (var item in result.GetProperty("Targets").EnumerateArray())
        {
            var title = item.GetProperty("Title").GetString()!;
            var target = browserPort == 0
                ? new DesktopTarget(
                    item.GetProperty("Handle").GetInt64(),
                    item.GetProperty("ProcessId").GetInt32(),
                    item.GetProperty("Started").GetInt64(),
                    item.GetProperty("Name").GetString()!,
                    title)
                : ReadTab(item, title);
            targets.Add(target);
            _ = _listed.Add(target);
        }

        return [.. targets];
    }

    /// <inheritdoc/>
    public async Task<DesktopCapture> CaptureAsync(DesktopTarget target, CancellationToken token)
    {
        Volatile.Write(ref _review, null);
        var result = await ComputerUsePipe.CallAsync(
            browserPort == 0 ? "testing_window_capture" : "testing_tab_capture",
            writer => WriteTarget(writer, target),
            token).ConfigureAwait(false);
        var buttons = new List<DesktopButton>();
        foreach (var item in result.GetProperty("Buttons").EnumerateArray())
        {
            buttons.Add(new(item.GetProperty("Id").GetInt32(), item.GetProperty("Name").GetString()!, item.GetProperty("Identity").GetString()!));
        }

        var png = result.GetProperty("Png").GetBytesFromBase64();
        var capture = new DesktopCapture(target, png, result.GetProperty("Context").GetString()!, [.. buttons]);
        Volatile.Write(ref _review, capture);
        return capture;
    }

    /// <inheritdoc/>
    public async Task InvokeAsync(DesktopCapture capture, int id, CancellationToken token)
    {
        if (!ReferenceEquals(Interlocked.Exchange(ref _review, null), capture) || Array.Find(capture.Buttons, button => button.Id == id) is not { } selected)
        {
            throw new InvalidOperationException("Capture the target again before choosing a button.");
        }

        var result = await ComputerUsePipe.CallAsync(
            browserPort == 0 ? "testing_window_invoke" : "testing_tab_invoke",
            writer =>
            {
                WriteTarget(writer, capture.Target);
                writer.WriteString("identity", selected.Identity);
                writer.WriteString("name", selected.Name);
            },
            token).ConfigureAwait(false);
        if (!result.TryGetProperty("Ok", out var ok) || !ok.GetBoolean())
        {
            throw new InvalidOperationException("The action was not confirmed. Check the application before trying again.");
        }
    }

    /// <summary>Creates a session-local tab label without exposing its debugger URL.</summary>
    /// <param name="item">Tab record.</param>
    /// <param name="title">Page title.</param>
    /// <returns>Local selector.</returns>
    private DesktopTarget ReadTab(JsonElement item, string title)
    {
        var url = item.GetProperty("Url").GetString()!;
        var target = new DesktopTarget(_tabs.Count + 1, 0, 0, new Uri(url).Authority, title);
        _tabs.Add(target, (item.GetProperty("Id").GetString()!, url));
        return target;
    }

    /// <summary>Writes only the configured local port.</summary>
    /// <param name="writer">Call arguments.</param>
    private void WritePort(Utf8JsonWriter writer)
    {
        if (browserPort != 0)
        {
            writer.WriteNumber("port", browserPort);
        }
    }

    /// <summary>Rejects unlisted targets, including previously refreshed selections.</summary>
    /// <param name="writer">Call arguments.</param>
    /// <param name="target">Reviewed target.</param>
    /// <exception cref="InvalidOperationException">The owner must refresh the selection.</exception>
    private void WriteTarget(Utf8JsonWriter writer, DesktopTarget target)
    {
        if (!_listed.Contains(target))
        {
            throw new InvalidOperationException("Refresh and select the target again.");
        }

        if (_tabs.TryGetValue(target, out var tab))
        {
            WritePort(writer);
            writer.WriteString("targetId", tab.Id);
            writer.WriteString("url", tab.Url);
            return;
        }

        writer.WriteNumber("handle", target.Handle);
        writer.WriteNumber("processId", target.ProcessId);
        writer.WriteNumber("started", target.Started);
        writer.WriteString("title", target.Title);
    }
}
