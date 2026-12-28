// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Nodes;

namespace AgentGrid.App.Services;

/// <summary>Reloads a reviewed preview and reacquires only its structural target.</summary>
internal static class PreviewRetest
{
    /// <summary>The maximum wait for a replacement document and target.</summary>
    private const int ReloadSeconds = 15;

    /// <summary>The interval between replacement document checks.</summary>
    private const int PollMilliseconds = 100;

    /// <summary>The script that validates the replacement document and establishes a fresh selection.</summary>
    private const string Reacquire = """
        (() => {
          const expected = EXPECTED_SELECTION;
          if (window.__agentGridReloadToken === expected.token) return 'waiting';
          if (location.href !== expected.page || document.documentURI !== expected.page) return 'navigated';
          if (document.readyState !== 'complete') return 'waiting';
          window.__agentGridSelection = null;
          window.__agentGridElement = null;
          const privateSelector = 'input,textarea,select,[contenteditable],iframe,[data-private],[data-sensitive],[data-secret],' +
            '[data-no-share],[data-agentgrid-private],[role="textbox"],[role="searchbox"],[role="combobox"]';
          let el = null, x = expected.x, y = expected.y, width = expected.width, height = expected.height;
          if (expected.target !== 'region') {
            let matches;
            try { matches = document.querySelectorAll(expected.target); } catch { return 'unsafe'; }
            if (matches.length === 0) return 'waiting';
            if (matches.length !== 1) return 'unsafe';
            el = matches[0];
            if (el.closest(privateSelector) || el.querySelector(privateSelector)) return 'unsafe';
            const r = el.getBoundingClientRect();
            x = r.x; y = r.y; width = r.width; height = r.height;
          }
          if (![x,y,width,height].every(Number.isFinite) || width <= 0 || height <= 0 ||
              x < 0 || y < 0 || x + width > innerWidth || y + height > innerHeight) return 'unsafe';
          for (const field of document.querySelectorAll(privateSelector)) {
            const r = field.getBoundingClientRect();
            if (r.width > 0 && r.height > 0 && r.left < x + width && r.right > x &&
                r.top < y + height && r.bottom > y) return 'unsafe';
          }
          window.__agentGridSelection = {
            page:location.href,document:crypto.randomUUID(),target:expected.target,x,y,width,height
          };
          window.__agentGridElement = el;
          const invalidate = () => { window.__agentGridSelection=null; window.__agentGridElement=null; };
          for (const event of ['pagehide','popstate','hashchange']) {
            if (window.__agentGridInvalidate) window.removeEventListener(event,window.__agentGridInvalidate);
            window.addEventListener(event,invalidate);
          }
          window.__agentGridInvalidate=invalidate;
          return 'ready';
        })()
        """;

    /// <summary>Reloads the exact reviewed page and reacquires safe current target bounds.</summary>
    /// <param name="browser">The owned preview browser.</param>
    /// <param name="selection">The previously reviewed structural selection.</param>
    /// <returns>The replacement document selection.</returns>
    /// <exception cref="InvalidOperationException">The selection is stale, unsafe, missing or redirected.</exception>
    internal static async Task<PreviewSelection> ReloadAsync(PreviewBrowser browser, PreviewSelection selection)
    {
        _ = PreviewSelection.LocalUrl(selection.Page);
        _ = selection.Review("Retest", true);
        await browser.ValidateAsync(selection);
        var reloadId = Guid.NewGuid().ToString("N");
        var expected = new JsonObject
        {
            ["token"] = reloadId,
            ["page"] = selection.Page,
            ["target"] = selection.Target,
            ["x"] = selection.X,
            ["y"] = selection.Y,
            ["width"] = selection.Width,
            ["height"] = selection.Height,
        };
        _ = await browser.EvaluateAsync($"window.__agentGridReloadToken = '{reloadId}'; window.__agentGridSelection = null; window.__agentGridElement = null; true");
        _ = await browser.CommandAsync("Page.reload", new JsonObject { ["ignoreCache"] = true });
        var script = Reacquire.Replace("EXPECTED_SELECTION", expected.ToJsonString(), StringComparison.Ordinal);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(ReloadSeconds));
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(PollMilliseconds));
        try
        {
            while (await timer.WaitForNextTickAsync(timeout.Token))
            {
                string? state;
                try
                {
                    state = (await browser.EvaluateAsync(script)).GetString();
                }
                catch (InvalidOperationException)
                {
                    // Chromium can briefly remove the execution context during document replacement.
                    continue;
                }

                if (state == "ready")
                {
                    return await browser.ReadAsync();
                }

                if (state is "unsafe" or "navigated")
                {
                    throw new InvalidOperationException("The reloaded page or target is unsafe or changed. Select and review it again.");
                }
            }
        }
        catch (OperationCanceledException error) when (timeout.IsCancellationRequested)
        {
            throw new InvalidOperationException("The reloaded page or selected target did not become ready. Select and review it again.", error);
        }

        throw new InvalidOperationException("The reloaded target is unavailable. Select and review it again.");
    }
}
