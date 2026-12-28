// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.App.Services;

/// <summary>Reads one explicitly requested, bounded category of optional preview context.</summary>
internal static class PreviewContext
{
    /// <summary>The shared identity and privacy checks, executed before any optional context is read.</summary>
    private const string Guard = """
        const el = window.__agentGridElement;
        const selection = window.__agentGridSelection;
        if (!(el instanceof Element) || !el.isConnected || el.ownerDocument !== document || el.getRootNode() !== document
            || !selection || selection.target === 'region'
            || selection.target !== TARGET || selection.document !== DOCUMENT || selection.page !== PAGE) return null;
        const privateSelector = 'input,textarea,select,option,[contenteditable],iframe,frame,object,embed,script,style,template,' +
            '[data-private],[data-sensitive],[data-secret],[data-no-share],[data-agentgrid-private],[autocomplete],form,' +
            '[role="textbox"],[role="combobox"],[role="searchbox"]';
        if (el.closest(privateSelector)) return null;
        const names = new Set(('html head body main section article aside nav header footer div span p a button ul ol li ' +
            'table thead tbody tfoot tr th td caption h1 h2 h3 h4 h5 h6 label fieldset legend figure figcaption ' +
            'details summary dialog strong em b i small pre code blockquote br hr img picture source video audio canvas').split(' '));
        const tag = node => names.has(node.localName) ? node.localName : 'div';
        """;

    /// <summary>A structural selector contains no page-authored identifier or attribute value.</summary>
    private const string Selector = """
        const path = [];
        for (let node = el; node; node = node.parentElement) {
            if (!names.has(node.localName) || path.length >= 32) return null;
            const position = Array.from(node.parentElement?.children || [node]).indexOf(node) + 1;
            path.unshift(node.localName + ':nth-child(' + position + ')');
        }
        const selector = path.join(' > ');
        return selector.length <= 2048 && document.querySelectorAll(selector).length === 1
            && document.querySelector(selector) === el ? selector : null;
        """;

    /// <summary>Source hints are accepted only from explicit project-relative instrumentation.</summary>
    private const string Source = """
        const location = el.getAttribute('data-source-location');
        const file = el.getAttribute('data-source-file');
        const line = el.getAttribute('data-source-line');
        const value = location || (file && line ? file + ':' + line : '');
        if (value.length > 512) return null;
        const match = /^([A-Za-z0-9_-]+(?:\/[A-Za-z0-9_.-]+)*\.[A-Za-z0-9]+):([1-9][0-9]{0,6})(?::([1-9][0-9]{0,6}))?$/.exec(value);
        if (!match || match[1].split('/').some(part => part === '.' || part === '..' || part.startsWith('.'))
            || /(?:^|\/)(?:node_modules|\.git|secrets?)(?:\/|$)/i.test(match[1])) return null;
        return match[1] + ':' + match[2] + (match[3] ? ':' + match[3] : '');
        """;

    /// <summary>Structural HTML omits all attributes, text, field values, and sensitive subtrees.</summary>
    private const string Html = """
        let remaining = 80;
        const render = (node, depth) => {
            if (remaining-- <= 0 || depth > 6 || node.matches(privateSelector)) return '';
            const name = tag(node);
            if (['br','hr','img','source'].includes(name)) return '<' + name + '>';
            let children = '';
            for (const child of node.children) {
                if (remaining <= 0) break;
                children += render(child, depth + 1);
            }
            return '<' + name + '>' + children + '</' + name + '>';
        };
        return render(el, 0);
        """;

    /// <summary>Computed layout styles exclude URLs, generated content, fonts, and custom properties.</summary>
    private const string Styles = """
        const style = getComputedStyle(el), result = [];
        const properties = ['display','position','box-sizing','width','height','min-width','min-height','max-width','max-height',
            'margin-top','margin-right','margin-bottom','margin-left','padding-top','padding-right','padding-bottom','padding-left',
            'gap','row-gap','column-gap','font-size','font-weight','line-height','text-align','color','background-color',
            'border-top-width','border-right-width','border-bottom-width','border-left-width','border-radius','opacity',
            'align-items','justify-content','flex-direction','flex-wrap','overflow-x','overflow-y'];
        for (const property of properties) {
            const value = style.getPropertyValue(property).trim();
            if (value.length <= 100 && /^[a-z0-9#%().,+\s-]+$/i.test(value)
                && !/url|var|attr|image|expression/i.test(value)) result.push(property + ': ' + value + ';');
        }
        return result.join('\n');
        """;

    /// <summary>Reads exactly one category after its individual opt-in action.</summary>
    /// <param name="browser">The dedicated preview browser.</param>
    /// <param name="selection">The selection reviewed by the user.</param>
    /// <param name="kind">Exactly selector, source, html, or styles.</param>
    /// <returns>The bounded optional context ready for user review.</returns>
    /// <exception cref="ArgumentException">The context category is unsupported.</exception>
    /// <exception cref="InvalidOperationException">The selection is stale, sensitive, or has no safe context.</exception>
    internal static async Task<string> ReadAsync(PreviewBrowser browser, PreviewSelection selection, string kind)
    {
        const int MaxCharacters = 8000;
        ArgumentNullException.ThrowIfNull(browser);
        ArgumentNullException.ThrowIfNull(selection);
        var body = kind switch
        {
            "selector" => Selector,
            "source" => Source,
            "html" => Html,
            "styles" => Styles,
            _ => throw new ArgumentException("Choose selector, source, html, or styles.", nameof(kind)),
        };
        await browser.ValidateAsync(selection);
        var guard = Guard.Replace("TARGET", $"\"{JsonEncodedText.Encode(selection.Target)}\"", StringComparison.Ordinal)
            .Replace("DOCUMENT", $"\"{JsonEncodedText.Encode(selection.Document)}\"", StringComparison.Ordinal)
            .Replace("PAGE", $"\"{JsonEncodedText.Encode(selection.Page)}\"", StringComparison.Ordinal);
        var result = await browser.EvaluateAsync($"(() => {{{guard}{body}}})()");
        await browser.ValidateAsync(selection);
        if (result.ValueKind != JsonValueKind.String || result.GetString() is not { Length: > 0 and <= MaxCharacters } context)
        {
            throw new InvalidOperationException("No safe optional context is available. Select a nonprivate element and try again.");
        }

        return context;
    }
}
