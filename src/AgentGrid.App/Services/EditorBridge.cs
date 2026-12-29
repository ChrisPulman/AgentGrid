// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Text;
using System.Text.Json;

namespace AgentGrid.App.Services;

/// <summary>An opt-in authenticated IPv4 loopback bridge for native editor clients.</summary>
internal sealed class EditorBridge : IAsyncDisposable
{
    /// <summary>The minimum user-managed token length.</summary>
    internal const int MinimumToken = 32;

    /// <summary>The default loopback port.</summary>
    internal const int DefaultPort = 42_871;

    /// <summary>The bounded body limit, allowing JSON escaping of selected text.</summary>
    private const int MaxBody = 786_432;

    /// <summary>The maximum simultaneous native clients.</summary>
    private const int MaxClients = 8;

    /// <summary>The number of frames before a stream reconnects.</summary>
    private const int StreamFrames = 20;

    /// <summary>The request deadline.</summary>
    private static readonly TimeSpan _deadline = TimeSpan.FromSeconds(45);

    /// <summary>How often shutdown checks outstanding requests.</summary>
    private static readonly TimeSpan _drainInterval = TimeSpan.FromMilliseconds(10);

    /// <summary>The transport listener.</summary>
    private readonly HttpListener _listener = new();

    /// <summary>Ends requests when the desktop closes.</summary>
    private readonly CancellationTokenSource _ending = new();

    /// <summary>The local user's secret.</summary>
    private readonly string _token;

    /// <summary>Lists local mappings.</summary>
    private readonly Func<Task<EditorCatalog>> _catalog;

    /// <summary>Dispatches reviewed context.</summary>
    private readonly Func<EditorContext, Task<Guid>> _send;

    /// <summary>Reads task state.</summary>
    private readonly Func<Guid, Task<EditorProgress>> _progress;

    /// <summary>The accept loop.</summary>
    private readonly Task _listening;

    /// <summary>The number of requests still using bridge resources.</summary>
    private int _active;

    /// <summary>Initializes a new instance of the <see cref="EditorBridge"/> class.</summary>
    /// <param name="port">The loopback port.</param>
    /// <param name="token">A user-managed secret.</param>
    /// <param name="catalog">Lists local projects.</param>
    /// <param name="send">Dispatches reviewed context.</param>
    /// <param name="progress">Reads task progress.</param>
    internal EditorBridge(int port, string token, Func<Task<EditorCatalog>> catalog, Func<EditorContext, Task<Guid>> send, Func<Guid, Task<EditorProgress>> progress)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(token.Length, MinimumToken);
        _token = token;
        _catalog = catalog;
        _send = send;
        _progress = progress;
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        _listener.Start();
        _listening = ListenAsync();
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _ending.CancelAsync().ConfigureAwait(false);
        _listener.Close();
        await _listening.ConfigureAwait(false);
        while (Volatile.Read(ref _active) > 0)
        {
            await Task.Delay(_drainInterval).ConfigureAwait(false);
        }

        _ending.Dispose();
    }

    /// <summary>Recognizes transport and context failures.</summary>
    /// <param name="exception">The failure.</param>
    /// <returns>Whether its message explains the problem.</returns>
    private static bool IsExpected(Exception exception) => exception is InvalidOperationException or JsonException or ArgumentException or IOException
        or HttpListenerException or OperationCanceledException or UnauthorizedAccessException;

    /// <summary>Accepts a bounded number of concurrent requests.</summary>
    /// <returns>The listener lifetime.</returns>
    private async Task ListenAsync()
    {
        try
        {
            while (!_ending.IsCancellationRequested)
            {
                // Closing the listener interrupts the accept. Await it directly so its exception is observed.
                var context = await _listener.GetContextAsync().ConfigureAwait(false);
                if (Interlocked.Increment(ref _active) > MaxClients)
                {
                    context.Response.StatusCode = (int)HttpStatusCode.TooManyRequests;
                    context.Response.Close();
                    _ = Interlocked.Decrement(ref _active);
                    continue;
                }

                _ = ServeAsync(context);
            }
        }
        catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or OperationCanceledException)
        {
            // Closing the application ends outstanding accepts.
        }
    }

    /// <summary>Authenticates and contains transport failures.</summary>
    /// <param name="context">The native request.</param>
    /// <returns>The request lifetime.</returns>
    private async Task ServeAsync(HttpListenerContext context)
    {
        try
        {
            context.Response.Headers["Cache-Control"] = "no-store";
            if (!IsAuthorized(context.Request))
            {
                context.Response.StatusCode = (int)HttpStatusCode.Forbidden;
                return;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_ending.Token);
            timeout.CancelAfter(_deadline);
            await RouteAsync(context, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            await ReportAsync(context, exception.Message).ConfigureAwait(false);
        }
        finally
        {
            context.Response.Close();
            _ = Interlocked.Decrement(ref _active);
        }
    }

    /// <summary>Checks native-client credentials and rejects browser origins.</summary>
    /// <param name="request">The request.</param>
    /// <returns>Whether it is authorized.</returns>
    private bool IsAuthorized(HttpListenerRequest request) => request.Headers[HttpRequestHeader.Authorization.ToString()] == $"Bearer {_token}"
        && request.Headers["Origin"] is null && request.RemoteEndPoint is { Address: var address } && IPAddress.IsLoopback(address);

    /// <summary>Routes the three local bridge operations.</summary>
    /// <param name="context">The request.</param>
    /// <param name="cancellationToken">The request deadline.</param>
    /// <returns>The response write.</returns>
    private async Task RouteAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        context.Response.ContentType = "application/json";
        switch ((context.Request.HttpMethod, context.Request.Url?.AbsolutePath))
        {
            case ("GET", "/catalog"):
            {
                var catalog = await _catalog().ConfigureAwait(false);
                await JsonSerializer.SerializeAsync(context.Response.OutputStream, catalog, EditorJsonContext.Default.EditorCatalog, cancellationToken).ConfigureAwait(false);
                break;
            }

            case ("POST", "/context"):
            {
                await SendAsync(context, cancellationToken).ConfigureAwait(false);
                break;
            }

            case ("GET", "/progress"):
            {
                await StreamAsync(context, cancellationToken).ConfigureAwait(false);
                break;
            }

            default:
            {
                context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                break;
            }
        }
    }

    /// <summary>Validates a bounded body before dispatch.</summary>
    /// <param name="context">The request.</param>
    /// <param name="cancellationToken">The deadline.</param>
    /// <returns>The response write.</returns>
    /// <exception cref="InvalidOperationException">The snapshot is missing.</exception>
    private async Task SendAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        if (context.Request.ContentLength64 is < 1 or > MaxBody || context.Request.ContentType?.StartsWith("application/json", StringComparison.Ordinal) != true)
        {
            // Closing while a local editor is still uploading can reset the socket before it receives 413.
            // Discard only bounded, known-length data under the existing per-request deadline.
            const int DrainLimit = MaxBody * 2;
            if (context.Request.ContentLength64 is > 0 and <= DrainLimit)
            {
                await context.Request.InputStream.CopyToAsync(Stream.Null, cancellationToken).ConfigureAwait(false);
            }

            context.Response.StatusCode = (int)HttpStatusCode.RequestEntityTooLarge;
            return;
        }

        var selection = await JsonSerializer.DeserializeAsync(context.Request.InputStream, EditorJsonContext.Default.EditorContext, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The editor context is missing.");
        selection.Validate();
        var id = await _send(selection).ConfigureAwait(false);
        await JsonSerializer.SerializeAsync(context.Response.OutputStream, new(id, string.Empty), EditorJsonContext.Default.EditorReply, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Streams bounded progress frames and reconnects without duplicating a task.</summary>
    /// <param name="context">The request.</param>
    /// <param name="cancellationToken">The deadline.</param>
    /// <returns>The stream.</returns>
    /// <exception cref="InvalidOperationException">The task identifier is missing.</exception>
    private async Task StreamAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(context.Request.QueryString["task"], out var task))
        {
            throw new InvalidOperationException("Choose a task identifier.");
        }

        context.Response.ContentType = "application/x-ndjson";
        context.Response.SendChunked = true;
        for (var index = 0; index < StreamFrames; index++)
        {
            var frame = await _progress(task).ConfigureAwait(false);
            var bytes = Encoding.UTF8.GetBytes($"{JsonSerializer.Serialize(frame, EditorJsonContext.Default.EditorProgress)}\n");
            await context.Response.OutputStream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            await context.Response.OutputStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            if (!frame.IsActive)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Reports failures when the client still listens.</summary>
    /// <param name="context">The request.</param>
    /// <param name="problem">The failure.</param>
    /// <returns>The response write.</returns>
    private async Task ReportAsync(HttpListenerContext context, string problem)
    {
        try
        {
            context.Response.StatusCode = (int)HttpStatusCode.BadRequest;
            await JsonSerializer.SerializeAsync(context.Response.OutputStream, new(Guid.Empty, problem), EditorJsonContext.Default.EditorReply, _ending.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            // A disconnected client leaves the task working in AgentGrid.
        }
    }
}
