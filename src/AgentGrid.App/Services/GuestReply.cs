// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace AgentGrid.App.Services;

/// <summary>Holds an untrusted submission in memory until the owner decides.</summary>
/// <param name="Id">Stable local queue identity.</param>
/// <param name="Message">Guest message.</param>
/// <param name="FileName">Optional base name without a path.</param>
/// <param name="Content">Optional file bytes.</param>
internal sealed record GuestReply(Guid Id, string Message, string FileName, byte[] Content)
{
    /// <summary>Maximum UTF-16 message units.</summary>
    private const int MessageLimit = 4_000;

    /// <summary>Maximum bytes per file.</summary>
    private const int FileLimit = 256 * 1024;

    /// <summary>Accepted field count including the one-use ticket.</summary>
    private const int Fields = 4;

    /// <summary>Maximum filename length.</summary>
    private const int NameLimit = 100;

    /// <summary>Gets the attachment metadata without displaying executable content.</summary>
    public string AttachmentSummary => Content.Length == 0 ? "No attachment" : $"{FileName} · {Content.Length:N0} bytes";

    /// <summary>Gets a plain-text preview or an explicit warning for non-text attachments.</summary>
    public string AttachmentPreview
    {
        get
        {
            if (Content.Length == 0)
            {
                return string.Empty;
            }

            try
            {
                var text = new UTF8Encoding(false, true).GetString(Content);
                if (SafeText(text))
                {
                    return text;
                }
            }
            catch (DecoderFallbackException)
            {
                // Only expose strictly decoded text to the reviewer.
            }

            return "Binary attachment. No safe text preview. Accepting sends the entire file to the agent.";
        }
    }

    /// <summary>Rejects extra controls, arbitrary paths, and malformed or oversized attachments.</summary>
    /// <param name="fields">Parsed form.</param>
    /// <param name="reply">Validated submission.</param>
    /// <returns>Whether the form is safe to put before the owner.</returns>
    internal static bool TryCreate(Dictionary<string, string> fields, [NotNullWhen(true)] out GuestReply? reply)
    {
        reply = null;
        if (fields.Count != Fields || !fields.TryGetValue("message", out var text)
            || !fields.TryGetValue("filename", out var name) || !fields.TryGetValue("content", out var encoded))
        {
            return false;
        }

        if (text.Length > MessageLimit || !SafeText(text) || !TryFile(name, encoded, out var bytes))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(text) && bytes.Length == 0)
        {
            return false;
        }

        reply = new(Guid.NewGuid(), text, name, bytes);
        return true;
    }

    /// <summary>Decodes one bounded file without reading or creating a local path.</summary>
    /// <param name="name">Untrusted base name.</param>
    /// <param name="encoded">Untrusted base64.</param>
    /// <param name="bytes">Decoded bytes.</param>
    /// <returns>Whether the file is valid or absent.</returns>
    private static bool TryFile(string name, string encoded, out byte[] bytes)
    {
        bytes = [];
        if (name.Length == 0)
        {
            return encoded.Length == 0;
        }

        if (name.Length > NameLimit || name[0] is '.' or ' ' || name[^1] is '.' or ' ' || !SafeName(name))
        {
            return false;
        }

        var buffer = new byte[FileLimit];
        if (!Convert.TryFromBase64String(encoded, buffer, out var written) || written == 0)
        {
            return false;
        }

        bytes = buffer[..written];
        return true;
    }

    /// <summary>Restricts filenames to portable characters.</summary>
    /// <param name="name">Proposed name.</param>
    /// <returns>Whether every character is permitted.</returns>
    private static bool SafeName(string name)
    {
        foreach (var character in name)
        {
            if (!char.IsLetterOrDigit(character) && character is not (' ' or '.' or '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Rejects control and invisible direction overrides.</summary>
    /// <param name="text">Untrusted text.</param>
    /// <returns>Whether the text can be previewed.</returns>
    private static bool SafeText(string text)
    {
        foreach (var character in text)
        {
            if ((char.IsControl(character) && character is not ('\t' or '\r' or '\n')) || char.GetUnicodeCategory(character) == System.Globalization.UnicodeCategory.Format)
            {
                return false;
            }
        }

        return true;
    }
}
