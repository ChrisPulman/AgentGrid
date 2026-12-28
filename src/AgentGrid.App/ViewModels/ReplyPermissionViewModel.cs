// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Captures a single untrusted request for explicit native consent.</summary>
internal sealed class ReplyPermissionViewModel : ViewModel
{
    /// <summary>The maximum JSON request length.</summary>
    private const int MaxRequest = 65_536;

    /// <summary>The maximum request nesting depth.</summary>
    private const int MaxDepth = 32;

    /// <summary>The maximum identifier length.</summary>
    private const int MaxName = 128;

    /// <summary>The JSON-RPC parameters property.</summary>
    private const string ParamsProperty = "params";

    /// <summary>The captured project.</summary>
    private readonly ProjectInfo _project;

    /// <summary>The online endpoint lookup.</summary>
    private readonly Func<Dictionary<string, NodeEndpoint>> _online;

    /// <summary>The project folders by host label.</summary>
    private readonly Dictionary<string, string> _folders;

    /// <summary>The original server identifier.</summary>
    private readonly string _server;

    /// <summary>The original request.</summary>
    private readonly string _request;

    /// <summary>Whether a decision has already been made.</summary>
    private int _decided;

    /// <summary>Initializes a new instance of the <see cref="ReplyPermissionViewModel"/> class.</summary>
    /// <param name="project">The captured project.</param>
    /// <param name="online">The online endpoint lookup.</param>
    /// <param name="folders">The project folders.</param>
    /// <param name="server">The untrusted server name.</param>
    /// <param name="request">The full JSON-RPC request.</param>
    internal ReplyPermissionViewModel(ProjectInfo project, Func<Dictionary<string, NodeEndpoint>> online, Dictionary<string, string> folders, string server, string request)
    {
        _project = project;
        _online = online;
        _folders = folders;
        _server = server;
        _request = request;
        Valid = project.Id != Guid.Empty && Validate(server, request);
        ProjectName = Escape(project.Name);
        Server = Escape(server);
        Request = Escape(request);
        var hosts = new List<string>();
        foreach (var host in online().Keys)
        {
            if (folders.TryGetValue(host, out var folder) && !string.IsNullOrWhiteSpace(folder))
            {
                hosts.Add(host);
            }
        }

        Hosts = [.. hosts];
    }

    /// <summary>Gets whether the captured request is valid.</summary>
    public bool Valid { get; }

    /// <summary>Gets the escaped active project name.</summary>
    public string ProjectName { get; }

    /// <summary>Gets the untrusted server name.</summary>
    public string Server { get; }

    /// <summary>Gets every byte of request text with invisible controls escaped.</summary>
    public string Request { get; }

    /// <summary>Gets the eligible online hosts.</summary>
    public string[] Hosts { get; }

    /// <summary>Gets or sets the explicitly selected host.</summary>
    public string? Host
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(CanAllow));
            }
        }
    }

    /// <summary>Gets whether an eligible host is explicitly selected.</summary>
    public bool CanAllow => Valid && Host is { } host && Array.IndexOf(Hosts, host) >= 0;

    /// <summary>Gets whether no paired host has a project folder.</summary>
    public bool NoHosts => Hosts.Length == 0;

    /// <summary>Validates a bounded, unambiguous JSON-RPC tool invocation.</summary>
    /// <param name="server">The server identifier.</param>
    /// <param name="request">The request JSON.</param>
    /// <returns>Whether the request is eligible for consent.</returns>
    internal static bool Validate(string server, string request)
    {
        if (!Name(server) || string.IsNullOrEmpty(request) || request.Length > MaxRequest)
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(request, new JsonDocumentOptions { MaxDepth = MaxDepth });
            var root = document.RootElement;
            if (!Envelope(root) || !Unique(root))
            {
                return false;
            }

            return Parameters(root.GetProperty(ParamsProperty));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Escapes invisible controls and directional formatting in plain text.</summary>
    /// <param name="text">The untrusted text.</param>
    /// <returns>The visibly escaped text.</returns>
    internal static string Escape(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (char.IsControl(character) || char.GetUnicodeCategory(character) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                _ = result.Append("\\u").Append(((int)character).ToString("X4", CultureInfo.InvariantCulture));
            }
            else
            {
                _ = result.Append(character);
            }
        }

        return result.ToString();
    }

    /// <summary>Rejects this request permanently.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal void Deny() => Interlocked.Exchange(ref _decided, 1);

    /// <summary>Consumes explicit approval once and invokes only the selected project host.</summary>
    /// <param name="call">The authenticated transport.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>The JSON-RPC response, or empty on denial or failure.</returns>
    internal async Task<string> AllowAsync(Func<NodeEndpoint, Guid, string, string, string, CancellationToken, Task<string>> call, CancellationToken token)
    {
        if (Interlocked.Exchange(ref _decided, 1) != 0)
        {
            return string.Empty;
        }

        if (token.IsCancellationRequested || !TryScope(out var endpoint, out var folder))
        {
            return string.Empty;
        }

        try
        {
            return await call(endpoint, _project.Id, folder, _server, _request, token);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or System.Net.Http.HttpRequestException or OperationCanceledException or JsonException)
        {
            return string.Empty;
        }
    }

    /// <summary>Checks a short ASCII identifier, excluding addresses.</summary>
    /// <param name="name">The identifier.</param>
    /// <returns>Whether the identifier is safe and bounded.</returns>
    private static bool Name(string? name)
    {
        if (name is not { Length: > 0 and <= MaxName })
        {
            return false;
        }

        foreach (var character in name)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks JSON objects recursively for duplicate keys.</summary>
    /// <param name="element">The JSON value.</param>
    /// <returns>Whether every object has unique keys.</returns>
    private static bool Unique(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name) || !Unique(property.Value))
                {
                    return false;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (!Unique(item))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Checks the exact JSON-RPC envelope.</summary>
    /// <param name="root">The request object.</param>
    /// <returns>Whether the envelope is complete.</returns>
    private static bool Envelope(JsonElement root) => root.ValueKind == JsonValueKind.Object
        && Text(root, "jsonrpc", "2.0") && Text(root, "method", "tools/call")
        && root.TryGetProperty("id", out var id) && id.ValueKind is JsonValueKind.String or JsonValueKind.Number
        && root.TryGetProperty(ParamsProperty, out _) && Properties(root, ["jsonrpc", "method", "id", ParamsProperty]);

    /// <summary>Checks the exact tool parameters.</summary>
    /// <param name="parameters">The request parameters.</param>
    /// <returns>Whether the parameters describe a tool invocation.</returns>
    private static bool Parameters(JsonElement parameters) => parameters.ValueKind == JsonValueKind.Object
        && parameters.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String && Name(name.GetString())
        && parameters.TryGetProperty("arguments", out var arguments) && arguments.ValueKind == JsonValueKind.Object
        && Properties(parameters, ["name", "arguments"]);

    /// <summary>Checks a JSON string property.</summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The property name.</param>
    /// <param name="expected">The expected text.</param>
    /// <returns>Whether the property matches.</returns>
    private static bool Text(JsonElement element, string name, string expected) => element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String && value.GetString() == expected;

    /// <summary>Rejects unknown properties.</summary>
    /// <param name="element">The JSON object.</param>
    /// <param name="allowed">The allowed property names.</param>
    /// <returns>Whether every property is allowed.</returns>
    private static bool Properties(JsonElement element, string[] allowed)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (Array.IndexOf(allowed, property.Name) < 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Resolves the explicit host in the captured project scope.</summary>
    /// <param name="endpoint">The current pinned endpoint.</param>
    /// <param name="folder">The captured project folder.</param>
    /// <returns>Whether the scope remains available.</returns>
    private bool TryScope(out NodeEndpoint endpoint, out string folder)
    {
        endpoint = null!;
        folder = string.Empty;
        return Valid && Host is { } host && Array.IndexOf(Hosts, host) >= 0
            && _folders.TryGetValue(host, out folder!) && _online().TryGetValue(host, out endpoint!);
    }
}
