// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.App.Desktop;
using AgentGrid.Core.Client;
using Avalonia.Media.Imaging;

namespace AgentGrid.App.ViewModels;

/// <summary>Reviews a single window locally before sharing any of its contents.</summary>
/// <param name="service">Local desktop adapter.</param>
/// <param name="nodes">Available paired nodes.</param>
/// <param name="attach">Stages approved files.</param>
internal sealed partial class DesktopViewModel(
    IDesktopService service,
    Dictionary<string, NodeEndpoint> nodes,
    Action<string, IReadOnlyDictionary<string, byte[][]>> attach) : ViewModel, IDisposable
{
    /// <summary>Window lifetime.</summary>
    private readonly CancellationTokenSource _closing = new();

    /// <summary>Display labels mapped to stable identities.</summary>
    private readonly Dictionary<string, DesktopTarget> _targets = [];

    /// <summary>Current local snapshot.</summary>
    private DesktopCapture? _capture;

    /// <summary>Gets the available window labels.</summary>
    public string[] Windows => [.. _targets.Keys];

    /// <summary>Gets the paired nodes.</summary>
    public string[] Nodes => [.. nodes.Keys];

    /// <summary>Gets or sets the named window.</summary>
    public string? Selected
    {
        get;
        set
        {
            if (Busy || Active || value == field)
            {
                return;
            }

            ClearCapture();
            _ = Set(ref field, value);
            Status = "Capture the selected window to review locally.";
        }
    }

    /// <summary>Gets or sets the paired node.</summary>
    public string? Node
    {
        get;
        set
        {
            if (!Active)
            {
                _ = Set(ref field, value);
            }
        }
    }

    /// <summary>Gets the reviewed image.</summary>
    public Bitmap? Preview { get; private set => Set(ref field, value); }

    /// <summary>Gets the reviewed accessibility description.</summary>
    public string Context { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the last outcome.</summary>
    public string Status { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether the local adapter is working.</summary>
    public bool Busy { get; private set => Set(ref field, value); }

    /// <summary>Gets whether the current review was attached.</summary>
    public bool Attached { get; private set => Set(ref field, value); }

    /// <summary>Gets whether a local snapshot is ready.</summary>
    public bool HasCapture => _capture is not null;

    /// <inheritdoc/>
    public void Dispose()
    {
        Stop();
        _closing.Cancel();
        _closing.Dispose();
        ClearCapture();
    }

    /// <summary>Refreshes visible windows without capturing them.</summary>
    /// <returns>The local lookup.</returns>
    internal async Task RefreshAsync()
    {
        if (Busy || Active || _closing.IsCancellationRequested)
        {
            return;
        }

        Selected = null;
        Busy = true;
        _targets.Clear();
        Status = "Finding open windows…";
        try
        {
            foreach (var target in await service.ListAsync(_closing.Token))
            {
                _targets[$"{target.Name}  ·  {target.Title}  [{target.Handle:X}]"] = target;
            }

            Status = _targets.Count == 0 ? "No eligible windows found." : "Choose a window to review locally.";
        }
        catch (Exception error) when (Handled(error))
        {
            Status = Explanation(error);
        }
        finally
        {
            Raise(nameof(Windows));
            Busy = false;
        }
    }

    /// <summary>Prepares a local image and semantic description.</summary>
    /// <returns>The local review.</returns>
    internal async Task CaptureAsync()
    {
        if (Busy || Active || _closing.IsCancellationRequested || Selected is null || !_targets.TryGetValue(Selected, out var target))
        {
            return;
        }

        Busy = true;
        ClearCapture();
        Status = "Checking window permissions and sensitive controls…";
        try
        {
            var capture = await service.CaptureAsync(target, _closing.Token);
            if (_closing.IsCancellationRequested || target != capture.Target)
            {
                Status = "The window changed. Refresh and try again.";
                return;
            }

            await using var stream = new MemoryStream(capture.Png, writable: false);
            Preview = new(stream);
            Context = capture.Context;
            _capture = capture;
            Raise(nameof(HasCapture));
            Status = "Review both attachments for private information. Nothing has been shared.";
        }
        catch (Exception error) when (Handled(error))
        {
            Status = Explanation(error);
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Stages exactly the reviewed files.</summary>
    internal void Attach()
    {
        if (_capture is not { } current || Attached)
        {
            return;
        }

        try
        {
            attach(
                $"Desktop window • {current.Target.Name}",
                new Dictionary<string, byte[][]> { ["screenshot"] = [current.Png], ["accessibility"] = [Encoding.UTF8.GetBytes(current.Context)] });
            Attached = true;
            Status = "Both files are in your draft. Review them there before sending.";
        }
        catch (Exception error) when (Handled(error))
        {
            Status = "Could not stage the files. Check disk access and try again.";
        }
    }

    /// <summary>Checks expected local and relay failures.</summary>
    /// <param name="error">Reported error.</param>
    /// <returns>Whether the operation can be retried.</returns>
    private static bool Handled(Exception error) =>
        error is InvalidOperationException or UnauthorizedAccessException or IOException or OperationCanceledException or ArgumentException
        or System.Net.Sockets.SocketException or System.Security.Authentication.AuthenticationException;

    /// <summary>Describes local adapter failures.</summary>
    /// <param name="error">Reported error.</param>
    /// <returns>A user-facing explanation.</returns>
    private static string Explanation(Exception error) =>
        error is InvalidOperationException ? error.Message : "Window unavailable. Check desktop permissions and refresh.";

    /// <summary>Discards staged local data.</summary>
    private void ClearCapture()
    {
        _capture = null;
        Preview?.Dispose();
        Preview = null;
        Context = string.Empty;
        Attached = false;
        Raise(nameof(HasCapture));
    }
}
