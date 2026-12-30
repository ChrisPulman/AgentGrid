// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Text;

namespace AgentGrid.App.Services;

/// <summary>Serves a single consented task through an IPv4 loopback listener.</summary>
internal sealed class BrowserCompanion : IAsyncDisposable
{
    /// <summary>The media type for an empty failure response.</summary>
    private const string PlainText = "text/plain";

    /// <summary>The first unprivileged port.</summary>
    private const int FirstPort = 1024;

    /// <summary>The largest TCP port.</summary>
    private const int LastPort = 65_535;

    /// <summary>The two parts of a form field.</summary>
    private const int PairLength = 2;

    /// <summary>The form reader's buffer size.</summary>
    private const int BufferSize = 1024;

    /// <summary>The allowed body read duration.</summary>
    private static readonly TimeSpan _readTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Static content and submission bounds.</summary>
    private readonly BrowserSurface _surface;

    /// <summary>The exact loopback listener.</summary>
    private readonly HttpListener _listener = new();

    /// <summary>The user-provisioned browser origin.</summary>
    private readonly string _origin;

    /// <summary>Reads escaped markup on the desktop thread.</summary>
    private readonly Func<Task<string>> _read;

    /// <summary>Applies checked actions on the desktop thread.</summary>
    private readonly Func<string, Dictionary<string, string>, Task<bool>> _act;

    /// <summary>Ends the listener and pending reads.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>The request loop.</summary>
    private readonly Task _work;

    /// <summary>Initializes a new instance of the <see cref="BrowserCompanion"/> class.</summary>
    /// <param name="port">The loopback port.</param>
    /// <param name="origin">The exact browser origin.</param>
    /// <param name="read">Reads escaped task markup on the desktop thread.</param>
    /// <param name="act">Checks and applies an action on the desktop thread.</param>
    /// <param name="surface">Isolated page and body limit.</param>
    /// <param name="clock">Expiry clock.</param>
    /// <exception cref="ArgumentException">The origin is unsafe.</exception>
    /// <exception cref="HttpListenerException">The loopback prefix cannot be reserved.</exception>
    internal BrowserCompanion(
        int port,
        string origin,
        Func<Task<string>> read,
        Func<string, Dictionary<string, string>, Task<bool>> act,
        BrowserSurface? surface = null,
        TimeProvider? clock = null)
    {
        if (!IsSafeOrigin(origin, port))
        {
            throw new ArgumentException("Use the loopback URL or a private HTTPS origin without a path.", nameof(origin));
        }

        _origin = origin;
        _read = read;
        _act = act;
        _surface = surface ?? BrowserSurface.Control;
        Grant = new(clock ?? TimeProvider.System);
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        try
        {
            _listener.Start();
        }
        catch (HttpListenerException)
        {
            _listener.Close();
            _stop.Dispose();
            throw;
        }

        _work = RunAsync();
    }

    /// <summary>Gets the revocable credential.</summary>
    internal BrowserGrant Grant { get; }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        Grant.Revoke();
        await _stop.CancelAsync().ConfigureAwait(false);
        _listener.Close();
        await _work.ConfigureAwait(false);
        _stop.Dispose();
    }

    /// <summary>Validates a user-provisioned origin without accepting arbitrary HTTP hosts.</summary>
    /// <param name="origin">The origin.</param>
    /// <param name="port">The local listener port.</param>
    /// <returns>Whether it is an exact origin.</returns>
    internal static bool IsSafeOrigin(string origin, int port) => port is >= FirstPort and <= LastPort
        && Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.UserInfo.Length == 0
        && uri.AbsolutePath == "/" && uri.Query.Length == 0 && uri.Fragment.Length == 0
        && origin == uri.GetLeftPart(UriPartial.Authority)
        && (origin == $"http://127.0.0.1:{port}" || uri.Scheme == Uri.UriSchemeHttps);

    /// <summary>Parses bounded form data and rejects ambiguous duplicate fields.</summary>
    /// <param name="body">The form.</param>
    /// <returns>The fields.</returns>
    /// <exception cref="InvalidDataException">The form is malformed or ambiguous.</exception>
    internal static Dictionary<string, string> Parse(string body)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in body.Split('&'))
        {
            var pair = part.Split('=', PairLength);
            if (pair.Length != PairLength || !result.TryAdd(WebUtility.UrlDecode(pair[0]), WebUtility.UrlDecode(pair[1])))
            {
                throw new InvalidDataException("Invalid form.");
            }
        }

        return result;
    }

    /// <summary>Returns an empty error response without exposing protected content.</summary>
    /// <param name="response">The current response.</param>
    /// <param name="status">The rejection status.</param>
    /// <returns>An empty response.</returns>
    private static (string Body, string ContentType) Reject(HttpListenerResponse response, HttpStatusCode status)
    {
        response.StatusCode = (int)status;
        return (string.Empty, PlainText);
    }

    /// <summary>Reads requests serially so mutations never overlap.</summary>
    /// <returns>The listener's lifetime.</returns>
    private async Task RunAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                // Closing the listener interrupts the accept. Await it directly so its exception is observed.
                var context = await _listener.GetContextAsync().ConfigureAwait(false);
                await ServeAsync(context).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or OperationCanceledException)
            {
                Grant.Revoke();
                return;
            }
        }
    }

    /// <summary>Checks the socket and browser boundary without trusting forwarded headers.</summary>
    /// <param name="request">The request.</param>
    /// <returns>Whether it came through an allowed origin.</returns>
    private bool IsSafeRequest(HttpListenerRequest request)
    {
        if (request.RemoteEndPoint is not { Address: { } address } || !IPAddress.IsLoopback(address))
        {
            return false;
        }

        var origin = request.Headers["Origin"];
        if (_surface == BrowserSurface.Guest && request.HttpMethod == "GET" && request.Url?.AbsolutePath == "/")
        {
            return true;
        }

        return (origin is null || origin == _origin) && request.Headers["Sec-Fetch-Site"] != "cross-site";
    }

    /// <summary>Writes a response with restrictive security headers.</summary>
    /// <param name="context">The accepted loopback request.</param>
    /// <returns>The response operation.</returns>
    private async Task ServeAsync(HttpListenerContext context)
    {
        using var response = context.Response;

        // HttpListener can reset a reused connection while completing the previous response.
        // Tell clients to open a new connection for each request.
        response.KeepAlive = false;

        response.Headers["Cache-Control"] = "no-store";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["Content-Security-Policy"] = "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; "
            + "frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
        if (!IsSafeRequest(context.Request) || context.Request.Url?.Query.Length != 0)
        {
            response.StatusCode = (int)HttpStatusCode.Forbidden;
            return;
        }

        try
        {
            var (body, contentType) = await ReadResponseAsync(context.Request, response).ConfigureAwait(false);
            response.ContentType = contentType;
            var bytes = Encoding.UTF8.GetBytes(body);
            response.ContentLength64 = bytes.Length;
            await response.OutputStream.WriteAsync(bytes, _stop.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or OperationCanceledException or HttpListenerException or TimeoutException)
        {
            response.StatusCode = (int)HttpStatusCode.BadRequest;
        }
    }

    /// <summary>Routes the shell and the authenticated endpoints.</summary>
    /// <param name="request">The request.</param>
    /// <param name="response">Receives its status.</param>
    /// <returns>The body and media type.</returns>
    private async Task<(string Body, string ContentType)> ReadResponseAsync(HttpListenerRequest request, HttpListenerResponse response) =>
        (request.HttpMethod, request.Url?.AbsolutePath) switch
        {
            ("GET", "/") => (_surface.Html, "text/html; charset=utf-8"),
            ("GET", "/app.js") => (_surface.Script, "text/javascript; charset=utf-8"),
            ("GET", "/app.css") => (_surface.Style, "text/css; charset=utf-8"),
            ("GET", "/state") => await ReadStateAsync(request, response).ConfigureAwait(false),
            ("POST", "/action") => await SubmitActionAsync(request, response).ConfigureAwait(false),
            _ => Reject(response, HttpStatusCode.BadRequest),
        };

    /// <summary>Requires a live grant before reading and again before disclosing state.</summary>
    /// <param name="request">The state request.</param>
    /// <param name="response">The current response.</param>
    /// <returns>Authorized state or an empty rejection.</returns>
    private async Task<(string Body, string ContentType)> ReadStateAsync(HttpListenerRequest request, HttpListenerResponse response)
    {
        var secret = request.Headers[nameof(HttpRequestHeader.Authorization)] ?? string.Empty;
        if (!Grant.Authorizes(secret))
        {
            return Reject(response, HttpStatusCode.Unauthorized);
        }

        var markup = await _read().ConfigureAwait(false);
        return Grant.Authorizes(secret) ? (markup, "text/html; charset=utf-8") : Reject(response, HttpStatusCode.Unauthorized);
    }

    /// <summary>Requires a live grant before accepting a form.</summary>
    /// <param name="request">The action request.</param>
    /// <param name="response">The current response.</param>
    /// <returns>The action result or an empty rejection.</returns>
    private async Task<(string Body, string ContentType)> SubmitActionAsync(HttpListenerRequest request, HttpListenerResponse response)
    {
        var secret = request.Headers[nameof(HttpRequestHeader.Authorization)] ?? string.Empty;
        if (!Grant.Authorizes(secret))
        {
            return Reject(response, HttpStatusCode.Unauthorized);
        }

        if (!IsActionRequest(request))
        {
            response.StatusCode = (int)HttpStatusCode.BadRequest;
            return (string.Empty, PlainText);
        }

        return (await ActAsync(request, response, secret).ConfigureAwait(false), "text/plain; charset=utf-8");
    }

    /// <summary>Requires a bounded same-origin form before any body is read.</summary>
    /// <param name="request">The request.</param>
    /// <returns>Whether it is an action request.</returns>
    private bool IsActionRequest(HttpListenerRequest request) => request.Headers["Origin"] == _origin && request.ContentType == "application/x-www-form-urlencoded"
        && request.ContentLength64 > 0 && request.ContentLength64 <= _surface.BodyLimit;

    /// <summary>Reads a bounded form under a deadline and asks the desktop to consume its ticket.</summary>
    /// <param name="request">The request.</param>
    /// <param name="response">Receives its status.</param>
    /// <param name="secret">The presented credential.</param>
    /// <returns>The delivery status.</returns>
    private async Task<string> ActAsync(HttpListenerRequest request, HttpListenerResponse response, string secret)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        deadline.CancelAfter(_readTimeout);
        using var reader = new StreamReader(request.InputStream, Encoding.UTF8, false, BufferSize, leaveOpen: true);
        var content = await reader.ReadToEndAsync(deadline.Token).WaitAsync(_readTimeout, _stop.Token).ConfigureAwait(false);
        if (!Grant.Authorizes(secret))
        {
            response.StatusCode = (int)HttpStatusCode.Unauthorized;
            return string.Empty;
        }

        var accepted = await _act(secret, Parse(content)).ConfigureAwait(false);
        response.StatusCode = (int)(accepted ? HttpStatusCode.OK : HttpStatusCode.Conflict);
        return accepted ? _surface.Accepted : "Action rejected. Refresh and review the task before trying again.";
    }
}
