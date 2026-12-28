// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AgentGrid.App.Services.Connectors;

/// <summary>Reads one approved spreadsheet column and appends reviewed text to that column.</summary>
/// <param name="http">The bounded authenticated API transport.</param>
internal sealed class GoogleChannel(ChannelHttp http) : IServiceChannel
{
    /// <summary>Marks appended results so polling does not create a feedback loop.</summary>
    private const string ResultMark = "[AgentGrid result] ";

    /// <summary>The maximum number of rows in a monitored column.</summary>
    private const int MaximumRows = 1000;

    /// <summary>The maximum reviewed cell text.</summary>
    private const int MaximumText = 4000;

    /// <summary>Characters permitted in spreadsheet IDs.</summary>
    private static readonly System.Buffers.SearchValues<char> _idCharacters = System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-");

    /// <inheritdoc/>
    public async Task<ChannelPost[]> ReadAsync(ChannelSource source, CancellationToken token)
    {
        var address = Address(source);
        using var request = Request(HttpMethod.Get, $"{address}?majorDimension=ROWS&valueRenderOption=FORMATTED_VALUE", source.Credential);
        var answer = await http.ReadAsync(request, token).ConfigureAwait(false);
        if (!answer.TryGetProperty("values", out var rows))
        {
            return [];
        }

        if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > MaximumRows)
        {
            throw new InvalidOperationException("The approved Google column must contain at most 1000 rows.");
        }

        List<ChannelPost> posts = [];
        var row = 0;
        foreach (var values in rows.EnumerateArray())
        {
            row++;
            if (ReadCell(values) is not { } text)
            {
                continue;
            }

            var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
            posts.Add(new($"row-{row}-{digest}", source.Target, source.Sender, text));
        }

        return [.. posts];
    }

    /// <inheritdoc/>
    public async Task SendAsync(ChannelSource source, ChannelPost post, string text, CancellationToken token)
    {
        var address = Address(source);
        if (post.ThreadId != source.Target || post.Sender != source.Sender || string.IsNullOrWhiteSpace(text) || text.Length > MaximumText)
        {
            throw new InvalidOperationException("Review a result for the approved Google spreadsheet and column.");
        }

        using var request = Request(HttpMethod.Post, $"{address}:append?valueInputOption=RAW&insertDataOption=OVERWRITE", source.Credential);
        await using var body = new MemoryStream();
        await using (var writer = new Utf8JsonWriter(body))
        {
            writer.WriteStartObject();
            writer.WriteString("range", source.Sender);
            writer.WriteString("majorDimension", "ROWS");
            writer.WriteStartArray("values");
            writer.WriteStartArray();
            writer.WriteStringValue($"{ResultMark}{text}");
            writer.WriteEndArray();
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        request.Content = new ByteArrayContent(body.ToArray());
        request.Content.Headers.ContentType = new("application/json");
        await http.SendAsync(request, token).ConfigureAwait(false);
    }

    /// <summary>Reads one bounded text cell and ignores the connector's own replies.</summary>
    /// <param name="row">One row returned by Google.</param>
    /// <returns>The incoming text, if supported.</returns>
    private static string? ReadCell(JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 1 || row[0].ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var text = row[0].GetString();
        return string.IsNullOrWhiteSpace(text) || text.Length > MaximumText || text.StartsWith(ResultMark, StringComparison.Ordinal) ? null : text;
    }

    /// <summary>Validates one spreadsheet ID and an explicit whole-column A1 range.</summary>
    /// <param name="source">The locally approved scope.</param>
    /// <returns>The fixed Google Sheets API endpoint.</returns>
    /// <exception cref="InvalidOperationException">The scope or token is invalid.</exception>
    private static string Address(ChannelSource source)
    {
        const int maximumId = 256;
        if (source.Kind != ChannelKind.Google || source.Target.Length is 0 or > maximumId
            || source.Target.AsSpan().IndexOfAnyExcept(_idCharacters) >= 0
            || !IsColumn(source.Sender) || string.IsNullOrWhiteSpace(source.Credential))
        {
            throw new InvalidOperationException("Choose a spreadsheet ID and one whole column, such as Tasks!A:A, with a Google access token.");
        }

        return $"https://sheets.googleapis.com/v4/spreadsheets/{source.Target}/values/{Uri.EscapeDataString(source.Sender)}";
    }

    /// <summary>Requires an explicit sheet and equal column letters on both sides.</summary>
    /// <param name="range">The proposed A1 scope.</param>
    /// <returns>Whether the range is one entire column.</returns>
    private static bool IsColumn(string range)
    {
        const int maximumRange = 200;
        const int maximumColumn = 3;
        var separator = range.LastIndexOf('!');
        if (range.Length > maximumRange || separator <= 0 || range.AsSpan().IndexOfAnyInRange(char.MinValue, '\u001f') >= 0)
        {
            return false;
        }

        var columns = range[(separator + 1)..].Split(':');
        return columns is [var first, var last] && first.Length is > 0 and <= maximumColumn && first == last
            && first.AsSpan().IndexOfAnyExceptInRange('A', 'Z') < 0;
    }

    /// <summary>Builds a request to the validated fixed-origin endpoint.</summary>
    /// <param name="method">HTTP verb.</param>
    /// <param name="address">Validated API address.</param>
    /// <param name="credential">The configured access token.</param>
    /// <returns>The owned request.</returns>
    private static HttpRequestMessage Request(HttpMethod method, string address, string credential)
    {
        var request = new HttpRequestMessage(method, address);
        request.Headers.Authorization = new("Bearer", credential);
        return request;
    }
}
