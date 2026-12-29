// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentGrid.App.Services;

/// <summary>Owns a dedicated Chromium process and its temporary profile.</summary>
internal sealed class PreviewBrowser : IDisposable
{
    /// <summary>The picker never reads DOM text, field values, IDs, classes or images.</summary>
    private const string Picker = """
        (() => {
          window.__agentGridCancel?.();
          window.__agentGridSelection = null;
          window.__agentGridElement = null;
          const region = REGION_MODE, documentId = crypto.randomUUID();
          let start;
          const stop = () => {
            document.removeEventListener('pointerdown', down, true);
            document.removeEventListener('pointerup', up, true);
            document.removeEventListener('keydown', key, true);
          };
          const click = e => { e.preventDefault(); e.stopImmediatePropagation(); document.removeEventListener('click',click,true); };
          const key = e => {
            if (e.key === 'Escape') { window.__agentGridSelection = null; stop(); }
            if (!region && e.key === 'Enter') {
              e.preventDefault(); e.stopImmediatePropagation(); start=[0,0];
              up({target:document.activeElement,clientX:0,clientY:0,preventDefault(){},stopImmediatePropagation(){}});
            }
          };
          const down = e => { e.preventDefault(); e.stopImmediatePropagation(); start = [e.clientX,e.clientY]; };
          const up = e => {
            e.preventDefault(); e.stopImmediatePropagation();
            if (!start) return;
            const el = e.target;
            const sensitive='input,textarea,select,[contenteditable],iframe,[data-private],[data-sensitive],[data-secret],[data-no-share],[data-agentgrid-private]';
            if (!(el instanceof Element) || el.closest(sensitive)) { stop(); return; }
            let target = 'region', x = Math.min(start[0],e.clientX), y = Math.min(start[1],e.clientY);
            let width = Math.abs(start[0]-e.clientX), height = Math.abs(start[1]-e.clientY);
            if (!region) {
              const r = el.getBoundingClientRect(); x=r.x; y=r.y; width=r.width; height=r.height;
              const path=[];
              for (let n=el; n && path.length<12; n=n.parentElement) {
                path.unshift(n.localName + ':nth-child(' + (Array.from(n.parentElement?.children || [n]).indexOf(n)+1) + ')');
              }
              target=path.join(' > ');
            }
            window.__agentGridElement = region ? null : el;
            window.__agentGridSelection = {page:location.href,document:documentId,target,x,y,width,height};
            document.addEventListener('click',click,true);
            setTimeout(() => document.removeEventListener('click',click,true),500);
            stop();
          };
          window.__agentGridCancel=stop;
          document.addEventListener('pointerdown',down,true);
          document.addEventListener('pointerup',up,true);
          document.addEventListener('keydown',key,true);
          const invalidate = () => { window.__agentGridSelection=null; window.__agentGridElement=null; stop(); };
          for (const event of ['pagehide','popstate','hashchange']) {
            if (window.__agentGridInvalidate) window.removeEventListener(event,window.__agentGridInvalidate);
            window.addEventListener(event,invalidate);
          }
          window.__agentGridInvalidate=invalidate;
          return true;
        })()
        """;

    /// <summary>Rejects a replaced element even if the DOM path and the address still match.</summary>
    private const string Identity = """
        (() => {
          const selection = window.__agentGridSelection, el = window.__agentGridElement;
          if (!selection || selection.page !== location.href) return false;
          if (selection.target === 'region') return el === null;
          if (!el?.isConnected || document.querySelector(selection.target) !== el) return false;
          const r = el.getBoundingClientRect();
          return r.x === selection.x && r.y === selection.y && r.width === selection.width && r.height === selection.height;
        })()
        """;

    /// <summary>The startup timeout.</summary>
    private const int StartupSeconds = 15;

    /// <summary>The protocol request timeout.</summary>
    private const int RequestSeconds = 5;

    /// <summary>The startup polling interval.</summary>
    private const int PollMilliseconds = 100;

    /// <summary>The graceful wait after terminating the owned process.</summary>
    private const int ExitMilliseconds = 5000;

    /// <summary>The largest accepted protocol response.</summary>
    private const int ResponseLimit = 16_384;

    /// <summary>Maximum encoded screenshot message including protocol overhead.</summary>
    private const int ImageLimit = 6 * 1024 * 1024;

    /// <summary>The shared client for owned loopback debugging endpoints.</summary>
    private static readonly HttpClient _client = new() { Timeout = TimeSpan.FromSeconds(RequestSeconds) };

    /// <summary>The owned profile.</summary>
    private readonly string _profile = Path.Combine(Path.GetTempPath(), "AgentGrid-preview", Guid.NewGuid().ToString("N"));

    /// <summary>The owned process.</summary>
    private Process? _process;

    /// <summary>The explicitly chosen page.</summary>
    private Uri? _page;

    /// <summary>The dedicated debugging port.</summary>
    private int _port;

    /// <summary>The selected browser target.</summary>
    private string? _target;

    /// <summary>Gets the loopback port of the explicitly opened disposable browser.</summary>
    internal int Port => _port;

    /// <inheritdoc/>
    public void Dispose()
    {
        _target = null;
        if (_process is not null)
        {
            if (!_process.HasExited)
            {
                _process.Kill(true);
                _ = _process.WaitForExit(ExitMilliseconds);
            }

            _process.Dispose();
            _process = null;
        }

        try
        {
            if (Directory.Exists(_profile))
            {
                Directory.Delete(_profile, true);
            }
        }
        catch (IOException)
        {
            // Chromium can release profile locks after its parent exits.
        }
        catch (UnauthorizedAccessException)
        {
            // The guide describes removing a locked temporary profile after closing Chromium.
        }
    }

    /// <summary>Opens only an explicitly selected local page in fresh browser state.</summary>
    /// <param name="executable">The Chromium executable.</param>
    /// <param name="address">The local page.</param>
    /// <param name="consent">Permission to connect and read structural selection metadata.</param>
    /// <param name="headless">Whether a test owns an invisible browser.</param>
    /// <returns>The opening task.</returns>
    /// <exception cref="ArgumentException">The executable or URL is invalid.</exception>
    /// <exception cref="InvalidOperationException">Consent is absent or a browser is already open.</exception>
    internal async Task OpenAsync(string executable, string address, bool consent, bool headless = false)
    {
        if (!consent)
        {
            throw new InvalidOperationException("Approve connecting to the local preview first.");
        }

        if (_process is not null)
        {
            throw new InvalidOperationException("Close this preview before opening another.");
        }

        _page = PreviewSelection.LocalUrl(address);
        if (!Path.IsPathFullyQualified(executable) || !File.Exists(executable))
        {
            throw new ArgumentException("Choose the full path of Chrome, Edge or Chromium.", nameof(executable));
        }

        _ = Directory.CreateDirectory(_profile);
        var start = new ProcessStartInfo(executable) { UseShellExecute = false };
        if (headless)
        {
            start.ArgumentList.Add("--headless=new");
        }

        string[] arguments =
        [
            $"--user-data-dir={_profile}", "--remote-debugging-address=127.0.0.1", "--remote-debugging-port=0",
            "--no-first-run", "--disable-sync", "--disable-extensions", "--new-window", _page.AbsoluteUri,
        ];
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        _process = Process.Start(start) ?? throw new InvalidOperationException("The preview browser could not start.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(StartupSeconds));
        try
        {
            await ConnectAsync(timeout.Token);
            await CheckAsync();
        }
        catch (OperationCanceledException error) when (timeout.IsCancellationRequested)
        {
            throw new InvalidOperationException("The local server is unavailable or the page redirected. Close and reopen the exact local URL.", error);
        }
    }

    /// <summary>Installs an element or region picker without reading text, attributes or field values.</summary>
    /// <param name="region">Whether to drag a region.</param>
    /// <returns>The picker task.</returns>
    internal async Task PickAsync(bool region)
    {
        await CheckAsync();
        _ = await EvaluateAsync(Picker.Replace("REGION_MODE", region ? "true" : "false", StringComparison.Ordinal));
    }

    /// <summary>Reads the explicit selection.</summary>
    /// <returns>The structural annotation.</returns>
    /// <exception cref="InvalidOperationException">No safe explicit selection exists.</exception>
    internal async Task<PreviewSelection> ReadAsync()
    {
        await CheckAsync();
        var value = await EvaluateAsync("JSON.stringify(window.__agentGridSelection || null)");
        using var json = JsonDocument.Parse(value.GetString() ?? "null");
        var item = json.RootElement;
        if (item.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("Select a noneditable element or drag a region in the preview first.");
        }

        return new(
            item.GetProperty("page").GetString()!,
            item.GetProperty("document").GetString()!,
            item.GetProperty("target").GetString()!,
            item.GetProperty("x").GetDouble(),
            item.GetProperty("y").GetDouble(),
            item.GetProperty("width").GetDouble(),
            item.GetProperty("height").GetDouble());
    }

    /// <summary>Rejects sharing a stale selection after navigation, reload or another pick.</summary>
    /// <param name="selection">The reviewed selection.</param>
    /// <returns>The validation task.</returns>
    /// <exception cref="InvalidOperationException">The selection changed after review.</exception>
    internal async Task ValidateAsync(PreviewSelection selection)
    {
        if (await ReadAsync() != selection || !(await EvaluateAsync(Identity)).GetBoolean())
        {
            throw new InvalidOperationException("The page or selection changed. Select and review it again.");
        }
    }

    /// <summary>Evaluates one bounded CDP request in the owned target.</summary>
    /// <param name="expression">The fixed script.</param>
    /// <returns>The resulting primitive.</returns>
    /// <exception cref="InvalidOperationException">The owned target is missing or its response is invalid.</exception>
    internal async Task<JsonElement> EvaluateAsync(string expression)
    {
        var envelope = await CommandAsync("Runtime.evaluate", new() { [nameof(expression)] = expression, ["returnByValue"] = true, ["awaitPromise"] = true });
        return envelope.GetProperty("result").GetProperty("value").Clone();
    }

    /// <summary>Sends a bounded command to the owned preview.</summary>
    /// <param name="method">Protocol operation.</param>
    /// <param name="parameters">Operation parameters.</param>
    /// <returns>The result envelope.</returns>
    /// <exception cref="InvalidOperationException">The owned target is unavailable or returned an invalid response.</exception>
    internal async Task<JsonElement> CommandAsync(string method, JsonObject parameters)
    {
        if (_target is null)
        {
            throw new InvalidOperationException("Open the preview first.");
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(RequestSeconds));
        using var socket = new ClientWebSocket();
        await socket.ConnectAsync(new($"ws://127.0.0.1:{_port}/devtools/page/{_target}"), timeout.Token);
        await using var stream = new MemoryStream();
        await using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("id", 1);
            writer.WriteString("method", method);
            writer.WritePropertyName("params");
            parameters.WriteTo(writer);
            writer.WriteEndObject();
        }

        await socket.SendAsync(stream.ToArray().AsMemory(), WebSocketMessageType.Text, true, timeout.Token);
        var buffer = new byte[method == "Page.captureScreenshot" ? ImageLimit : ResponseLimit];
        var count = 0;
        ValueWebSocketReceiveResult received;
        do
        {
            received = await socket.ReceiveAsync(buffer.AsMemory(count), timeout.Token);
            count += received.Count;
            if (count == buffer.Length || received.MessageType == WebSocketMessageType.Close)
            {
                throw new InvalidOperationException("The preview response was unavailable or too large.");
            }
        }
        while (!received.EndOfMessage);
        using var response = JsonDocument.Parse(buffer.AsMemory(0, count));
        if (response.RootElement.TryGetProperty("error", out _)
            || !response.RootElement.TryGetProperty("result", out var envelope) || envelope.TryGetProperty("exceptionDetails", out _))
        {
            throw new InvalidOperationException("The preview could not read the selection. Reopen it and try again.");
        }

        return envelope.Clone();
    }

    /// <summary>Checks exact page identity before touching the document.</summary>
    /// <returns>The check task.</returns>
    /// <exception cref="InvalidOperationException">The page navigated.</exception>
    private async Task CheckAsync()
    {
        var location = await EvaluateAsync("location.href === document.documentURI ? location.href : ''");
        if (location.GetString() != _page?.AbsoluteUri)
        {
            throw new InvalidOperationException("The preview navigated. Close and reopen the exact local URL.");
        }
    }

    /// <summary>Waits for the owned debug endpoint and initial document.</summary>
    /// <param name="token">The startup deadline.</param>
    /// <returns>The connection task.</returns>
    /// <exception cref="InvalidOperationException">The server is unavailable or redirected.</exception>
    private async Task ConnectAsync(CancellationToken token)
    {
        var marker = Path.Combine(_profile, "DevToolsActivePort");
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(PollMilliseconds));
        while (!File.Exists(marker))
        {
            _ = await timer.WaitForNextTickAsync(token);
        }

        var lines = await File.ReadAllLinesAsync(marker, token);
        if (lines.Length == 0 || !ushort.TryParse(lines[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port) || port == 0)
        {
            throw new InvalidOperationException("The test browser did not publish a valid debugging port.");
        }

        _port = port;
        while (_target is null)
        {
            _target = await FindTargetAsync(token);
            if (_target is null)
            {
                _ = await timer.WaitForNextTickAsync(token);
            }
        }

        while ((await EvaluateAsync("document.readyState === 'complete' && location.href === document.documentURI ? location.href : ''")).GetString() != _page?.AbsoluteUri)
        {
            _ = await timer.WaitForNextTickAsync(token);
        }
    }

    /// <summary>Finds only the explicitly selected page within the owned browser.</summary>
    /// <param name="token">The startup deadline.</param>
    /// <returns>The matching target, or null while it is being created.</returns>
    private async Task<string?> FindTargetAsync(CancellationToken token)
    {
        var json = await _client.GetStringAsync(new Uri($"http://127.0.0.1:{_port}/json/list"), token);
        using var targets = JsonDocument.Parse(json);
        foreach (var item in targets.RootElement.EnumerateArray())
        {
            if (item.GetProperty("type").GetString() != "page" || item.GetProperty("url").GetString() != _page?.AbsoluteUri)
            {
                continue;
            }

            return item.GetProperty("id").GetString();
        }

        return null;
    }
}
