// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Http.Headers;

namespace AgentGrid.App.Services.Automation;

/// <summary>Receives bounded webhook deliveries on the IPv4 loopback interface.</summary>
internal sealed class AutomationListener : IAsyncDisposable
{
    /// <summary>The only accepted route prefix.</summary>
    private const string RoutePrefix = "/agentgrid/hooks/";

    /// <summary>The maximum simultaneous deliveries.</summary>
    private const int MaxClients = 8;

    /// <summary>The canonical compact GUID length.</summary>
    private const int RouteIdLength = 32;

    /// <summary>The maximum metadata value length.</summary>
    private const int MetadataLength = 128;

    /// <summary>The SHA256 signature header length.</summary>
    private const int SignatureLength = 71;

    /// <summary>The largest final HTTP response code.</summary>
    private const int MaximumStatus = 599;

    /// <summary>The maximum discard length for a rejected known-length upload.</summary>
    private const int DrainLimit = HookValidator.MaxBytes * 2;

    /// <summary>The request deadline, including dispatch.</summary>
    private static readonly TimeSpan _deadline = TimeSpan.FromSeconds(10);

    /// <summary>The shutdown polling interval.</summary>
    private static readonly TimeSpan _drainInterval = TimeSpan.FromMilliseconds(10);

    /// <summary>The transport.</summary>
    private readonly HttpListener _listener = new();

    /// <summary>The shutdown signal.</summary>
    private readonly CancellationTokenSource _ending = new();

    /// <summary>The authenticated delivery processor.</summary>
    private readonly Func<HookRequest, Task<int>> _receive;

    /// <summary>The accept loop lifetime.</summary>
    private readonly Task _listening;

    /// <summary>The active transport handlers.</summary>
    private int _active;

    /// <summary>Prevents repeated disposal.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="AutomationListener"/> class.</summary>
    /// <param name="port">The configured loopback port.</param>
    /// <param name="receive">The delivery processor.</param>
    internal AutomationListener(int port, Func<HookRequest, Task<int>> receive)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, IPEndPoint.MinPort + 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
        ArgumentNullException.ThrowIfNull(receive);
        _receive = receive;
        _listener.Prefixes.Add($"http://127.0.0.1:{port}{RoutePrefix}");
        _listener.Start();
        _listening = ListenAsync();
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _ending.CancelAsync().ConfigureAwait(false);
        _listener.Close();
        await _listening.ConfigureAwait(false);
        while (Volatile.Read(ref _active) > 0)
        {
            await Task.Delay(_drainInterval).ConfigureAwait(false);
        }

        _ending.Dispose();
    }

    /// <summary>Checks headers that must occur exactly once with bounded values.</summary>
    /// <param name="request">The incoming request.</param>
    /// <param name="name">The protocol header.</param>
    /// <param name="maximum">The maximum value length.</param>
    /// <returns>The single value, or an empty value for invalid headers.</returns>
    private static string Header(HttpListenerRequest request, string name, int maximum)
    {
        var values = request.Headers.GetValues(name);
        return values is [var value] && value.Length > 0 && value.Length <= maximum && !value.Contains(',')
            ? value
            : string.Empty;
    }

    /// <summary>Contains transport failures without exposing request data.</summary>
    /// <param name="exception">The transport or processor failure.</param>
    /// <returns>Whether this is a recoverable request failure.</returns>
    private static bool IsExpected(Exception exception) => exception is IOException or HttpListenerException or ObjectDisposedException
        or OperationCanceledException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or TimeoutException or System.Text.Json.JsonException;

    /// <summary>Closes responses that may already have disconnected.</summary>
    /// <param name="response">The response.</param>
    /// <param name="status">The safe status code.</param>
    private static void Complete(HttpListenerResponse response, int status)
    {
        try
        {
            response.StatusCode = status;
            response.ContentLength64 = 0;
            response.Close();
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            // Shutdown or client disconnect can close the response first.
        }
    }

    /// <summary>Checks local origin and canonical endpoint routing.</summary>
    /// <param name="request">The incoming delivery.</param>
    /// <param name="routeId">The parsed configured route.</param>
    /// <returns>Zero for a valid endpoint, otherwise its HTTP status.</returns>
    private static int RouteStatus(HttpListenerRequest request, out Guid routeId)
    {
        routeId = Guid.Empty;
        if (request.RemoteEndPoint is not { Address: var address } || !IPAddress.IsLoopback(address) || request.Headers["Origin"] is not null)
        {
            return (int)HttpStatusCode.Forbidden;
        }

        var route = request.RawUrl;
        return request.HttpMethod != "POST" || route is null || !route.StartsWith(RoutePrefix, StringComparison.Ordinal)
            || route.Length != RoutePrefix.Length + RouteIdLength || !Guid.TryParseExact(route.AsSpan(RoutePrefix.Length), "N", out routeId)
            ? (int)HttpStatusCode.NotFound
            : 0;
    }

    /// <summary>Checks the media type and bounded delivery metadata.</summary>
    /// <param name="request">The incoming delivery.</param>
    /// <returns>Zero for valid headers, otherwise their HTTP status.</returns>
    private static int HeaderStatus(HttpListenerRequest request)
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType)
            || !string.Equals(contentType.MediaType, "application/json", StringComparison.OrdinalIgnoreCase)
            || request.Headers["Content-Encoding"] is not null)
        {
            return (int)HttpStatusCode.UnsupportedMediaType;
        }

        var delivery = Header(request, "X-GitHub-Delivery", MetadataLength);
        var eventName = Header(request, "X-GitHub-Event", MetadataLength);
        var signature = Header(request, "X-Hub-Signature-256", SignatureLength);
        return delivery.Length == 0 || eventName.Length == 0 || signature.Length != SignatureLength || !signature.StartsWith("sha256=", StringComparison.Ordinal)
            ? (int)HttpStatusCode.BadRequest
            : 0;
    }

    /// <summary>Discards bounded known-length rejected uploads so clients can observe their status.</summary>
    /// <param name="request">The rejected delivery.</param>
    /// <param name="cancellationToken">The request deadline.</param>
    /// <returns>The bounded discard operation.</returns>
    private static async Task DrainAsync(HttpListenerRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentLength64 is > 0 and <= DrainLimit)
        {
            await request.InputStream.CopyToAsync(Stream.Null, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Reads one byte beyond the accepted limit to detect oversized chunked uploads.</summary>
    /// <param name="request">The incoming delivery.</param>
    /// <param name="cancellationToken">The request deadline.</param>
    /// <returns>The bounded bytes, including a possible overflow sentinel.</returns>
    private static async Task<byte[]> ReadBodyAsync(HttpListenerRequest request, CancellationToken cancellationToken)
    {
        await using var body = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var length = await request.InputStream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, HookValidator.MaxBytes + 1 - (int)body.Length)), cancellationToken).ConfigureAwait(false);
            if (length == 0)
            {
                break;
            }

            await body.WriteAsync(buffer.AsMemory(0, length), cancellationToken).ConfigureAwait(false);
            if (body.Length > HookValidator.MaxBytes)
            {
                break;
            }
        }

        return body.ToArray();
    }

    /// <summary>Accepts a bounded number of simultaneous requests.</summary>
    /// <returns>The transport lifetime.</returns>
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
                    Complete(context.Response, (int)HttpStatusCode.TooManyRequests);
                    _ = Interlocked.Decrement(ref _active);
                    continue;
                }

                _ = ServeAsync(context);
            }
        }
        catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or OperationCanceledException)
        {
            // Disposing the listener ends the pending accept.
        }
    }

    /// <summary>Applies a request deadline and safe error responses.</summary>
    /// <param name="context">The received request.</param>
    /// <returns>The request lifetime.</returns>
    private async Task ServeAsync(HttpListenerContext context)
    {
        var status = (int)HttpStatusCode.InternalServerError;
        try
        {
            context.Response.Headers["Cache-Control"] = "no-store";
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_ending.Token);
            timeout.CancelAfter(_deadline);
            status = await ReceiveAsync(context.Request, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            status = (int)HttpStatusCode.RequestTimeout;
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            // The response deliberately contains neither exception messages nor delivery data.
        }
        finally
        {
            Complete(context.Response, status);
            _ = Interlocked.Decrement(ref _active);
        }
    }

    /// <summary>Reads only exact routes, strict headers and bounded JSON bodies.</summary>
    /// <param name="request">The delivery.</param>
    /// <param name="cancellationToken">The request deadline.</param>
    /// <returns>The processor or transport status.</returns>
    private async Task<int> ReceiveAsync(HttpListenerRequest request, CancellationToken cancellationToken)
    {
        var routeStatus = RouteStatus(request, out var routeId);
        if (routeStatus != 0)
        {
            return routeStatus;
        }

        var headerStatus = HeaderStatus(request);
        if (headerStatus != 0)
        {
            return headerStatus;
        }

        if (request.ContentLength64 is 0 or > HookValidator.MaxBytes)
        {
            await DrainAsync(request, cancellationToken).ConfigureAwait(false);
            return (int)HttpStatusCode.RequestEntityTooLarge;
        }

        var bytes = await ReadBodyAsync(request, cancellationToken).ConfigureAwait(false);
        if (bytes.Length > HookValidator.MaxBytes)
        {
            return (int)HttpStatusCode.RequestEntityTooLarge;
        }

        if (bytes.Length == 0)
        {
            return (int)HttpStatusCode.BadRequest;
        }

        var delivery = Header(request, "X-GitHub-Delivery", MetadataLength);
        var eventName = Header(request, "X-GitHub-Event", MetadataLength);
        var signature = Header(request, "X-Hub-Signature-256", SignatureLength);
        var status = await _receive(new(routeId, delivery, eventName, signature, bytes)).WaitAsync(cancellationToken).ConfigureAwait(false);
        return status is >= (int)HttpStatusCode.OK and <= MaximumStatus ? status : (int)HttpStatusCode.InternalServerError;
    }
}
