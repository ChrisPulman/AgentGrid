// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Text;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Splits streamed text into paragraphs, headings and code, so that only the last entry changes while text arrives.</summary>
internal sealed partial class Transcript
{
    /// <summary>The start and end of code.</summary>
    private const string Fence = "```";

    /// <summary>The language of a plan, which the sub-tasks show better.</summary>
    private const string PlanLanguage = "agentgrid";

    /// <summary>The length after which an entry is continued in a new one.</summary>
    private const int MaxLength = 4000;

    /// <summary>The text of the last entry.</summary>
    private readonly StringBuilder _text = new();

    /// <summary>The start of the current line in the text of the last entry.</summary>
    private int _lineStart;

    /// <summary>The last entry when it can still grow.</summary>
    private TranscriptItem? _open;

    /// <summary>The kind of text that arrives.</summary>
    private ItemKind _kind;

    /// <summary>Whether the text is inside a plan.</summary>
    private bool _isPlan;

    /// <summary>Gets the entries.</summary>
    public ObservableCollection<TranscriptItem> Items { get; } = [];

    /// <summary>Removes the last request and everything after it.</summary>
    internal void Rewind()
    {
        Close();
        _kind = ItemKind.Prompt;
        _isPlan = false;
        var isPrompt = false;
        while (Items.Count > 0 && !isPrompt)
        {
            isPrompt = Items[^1].IsPrompt;
            Items.RemoveAt(Items.Count - 1);
        }
    }

    /// <summary>Adds an entry that is complete.</summary>
    /// <param name="kind">The kind of entry.</param>
    /// <param name="text">The text.</param>
    internal void Add(ItemKind kind, string text)
    {
        Close();
        _kind = kind;
        _isPlan = false;
        Items.Add(new(kind, text));
    }

    /// <summary>Adds something the agent does. What it does in one go shares an entry, so that the answers stay in view.</summary>
    /// <param name="activity">The step.</param>
    internal void Add(in RunActivity activity)
    {
        Close();
        _kind = ItemKind.Activity;
        _isPlan = false;
        if (activity.Reply is { } reply && CreateReply(reply.Html, reply.Fallback, reply.Result, reply.Server) is { } content)
        {
            Items.Add(new(ItemKind.Answer, content.Fallback) { Reply = content });
            return;
        }

        if (Items.Count == 0 || Items[^1] is not StepsItem steps)
        {
            steps = new();
            Items.Add(steps);
        }

        steps.Add(activity);
    }

    /// <summary>Adds text that arrives in pieces.</summary>
    /// <param name="kind">Answer or reasoning.</param>
    /// <param name="text">The next piece.</param>
    internal void Append(ItemKind kind, StringBuilder text)
    {
        if (_kind != kind && !(kind == ItemKind.Answer && _kind == ItemKind.Code))
        {
            Close();
            _kind = kind;
            _isPlan = false;
        }

        foreach (var chunk in text.GetChunks())
        {
            AppendLines(chunk.Span);
        }

        Show();
    }

    /// <summary>Completes the text that arrived, because the agent went on to something else.</summary>
    internal void Complete()
    {
        if (_replyLanguage is not null)
        {
            FinishReplyLine(false);
            if (_replyLanguage is not null)
            {
                Items.Add(new(ItemKind.Code, _replyText.ToString()));
                ResetReply();
            }
        }

        if (_text.Length > _lineStart)
        {
            // The last line has no line break. It can still end code.
            EndLine();
            Show();
        }

        Close();
        _kind = ItemKind.Prompt;
        _isPlan = false;
    }

    /// <summary>Adds text line by line.</summary>
    /// <param name="text">The text.</param>
    private void AppendLines(ReadOnlySpan<char> text)
    {
        while (!text.IsEmpty)
        {
            var end = text.IndexOf('\n');
            if (_replyLanguage is not null)
            {
                AppendReplyLine(end < 0 ? text : text[..end]);
                if (end < 0)
                {
                    return;
                }

                text = text[(end + 1)..];
                FinishReplyLine(true);
                continue;
            }

            if (end < 0)
            {
                _ = _text.Append(text);
                return;
            }

            _ = _text.Append(text[..end].TrimEnd('\r'));
            text = text[(end + 1)..];
            EndLine();
        }
    }

    /// <summary>Decides what a complete line means.</summary>
    private void EndLine()
    {
        var line = _text.ToString(_lineStart, _text.Length - _lineStart);
        if (line.AsSpan().TrimStart().StartsWith(Fence, StringComparison.Ordinal))
        {
            SwitchCode(line);
            return;
        }

        var isParagraphEnd = _kind != ItemKind.Code && (line.Length == 0 || line[0] == '#');
        if (!isParagraphEnd && _text.Length < MaxLength)
        {
            _ = _text.Append('\n');
            _lineStart = _text.Length;
            return;
        }

        if (line.StartsWith('#') && _lineStart == 0)
        {
            _ = _text.Remove(0, line.Length - line.AsSpan().TrimStart('#').TrimStart().Length);
            Show();
            _open?.Kind = ItemKind.Heading;
        }

        Show();
        Close();
    }

    /// <summary>Starts or ends code.</summary>
    /// <param name="line">The line that says so.</param>
    private void SwitchCode(string line)
    {
        var language = line.Trim()[Fence.Length..].Trim();
        var capture = _kind == ItemKind.Answer && language is "html" or "mcp-app";
        _text.Length = _lineStart;
        Show();
        Close();
        var isStart = _kind != ItemKind.Code;
        _isPlan = isStart && line.Contains(PlanLanguage, StringComparison.Ordinal);
        _kind = isStart ? ItemKind.Code : ItemKind.Answer;
        if (capture)
        {
            _replyLanguage = language;
        }
    }

    /// <summary>Shows the text of the last entry.</summary>
    private void Show()
    {
        if (_isPlan || (_text.Length == 0 && _open is null))
        {
            return;
        }

        // A line that may become the start or end of code is not shown before it is complete.
        var length = IsFenceAhead() ? _lineStart : _text.Length;
        var text = _text.ToString(0, length).TrimEnd('\n');
        if (_open is not null)
        {
            _open.Text = text;
        }
        else if (text.Length > 0)
        {
            _open = new(_kind, text);
            Items.Add(_open);
        }
    }

    /// <summary>Checks whether the current line can still become the start or end of code.</summary>
    /// <returns>Whether it can.</returns>
    private bool IsFenceAhead() => _lineStart < _text.Length && _text[_lineStart] == Fence[0];

    /// <summary>Completes the last entry.</summary>
    private void Close()
    {
        if (_replyLanguage is not null)
        {
            FinishReplyLine(false);
            if (_replyLanguage is not null)
            {
                Items.Add(new(ItemKind.Code, _replyOverflow ? "Reply exceeds the 65536-byte limit." : _replyText.ToString()));
            }
        }

        ResetReply();
        _open = null;
        _lineStart = 0;
        _ = _text.Clear();
    }
}
