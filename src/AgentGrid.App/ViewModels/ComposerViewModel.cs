// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.App.Services;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using Avalonia.Media.Imaging;

namespace AgentGrid.App.ViewModels;

/// <summary>Collects what the user sends: the text, files, and the skills and MCP servers to use.</summary>
/// <param name="folder">Where to keep what the user pastes.</param>
internal sealed partial class ComposerViewModel(string folder) : ViewModel, IDisposable
{
    /// <summary>Length of the short host identifier used by the picker.</summary>
    private const int DevicePrefix = 8;

    /// <summary>The length from which pasted text becomes a file, so that the prompt stays readable.</summary>
    private const int LongText = 8000;

    /// <summary>Every skill and server of the grid, under the key of its family.</summary>
    private SortedDictionary<string, ToolViewModel> _tools = new(StringComparer.Ordinal);

    /// <summary>Gets the limits for the task being written.</summary>
    public TaskBudgetViewModel Budget { get; } = new();

    /// <summary>Gets or sets the text of the task.</summary>
    public string Prompt
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set
        {
            if (!Set(ref field, value ?? string.Empty))
            {
                return;
            }

            if (!IsSlashCommand)
            {
                AsText = false;
            }

            Raise(nameof(IsSlashCommand));
            Raise(nameof(HasSecrets));
            Raise(nameof(SecretStatus));
        }
    } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the grid goes on until the task is complete.</summary>
    public bool IsGoal
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => Set(ref field, value);
    }

    /// <summary>Gets or sets a value indicating whether shared local task memory is explicitly enabled.</summary>
    public bool SharedMemory
    {
        get;
        set
        {
            if (Set(ref field, value) && !value)
            {
                AllowCloudMemory = false;
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether recalled memory may be exported to cloud providers.</summary>
    public bool AllowCloudMemory { get; set => Set(ref field, SharedMemory && value); }

    /// <summary>Gets or sets the emulator selected for the next task.</summary>
    public TaskDevice? Device
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(HasDevice));
            Raise(nameof(DeviceLabel));
            Raise(nameof(HasDraft));
        }
    }

    /// <summary>Gets whether a draft device is selected.</summary>
    public bool HasDevice => Device is not null;

    /// <summary>Gets the visible draft selection.</summary>
    public string DeviceLabel => Device is { } choice
        ? $"Emulator · {(choice.TargetId == "auto" ? "Auto" : choice.TargetId)} · {choice.HostId.ToString("N")[..DevicePrefix]}"
        : string.Empty;

    /// <summary>Gets the files of the task.</summary>
    public ObservableCollection<AttachmentViewModel> Attachments { get; } = [];

    /// <summary>Gets a value indicating whether there are files.</summary>
    public bool HasAttachments => Attachments.Count > 0;

    /// <summary>Gets a value indicating whether the user has begun something that is not sent yet.</summary>
    public bool HasDraft => HasDevice || Prompt.Length > 0 || HasAttachments || References.Count > 0;

    /// <summary>Gets the reviewed source excerpts in the draft.</summary>
    public ObservableCollection<ProjectReference> References { get; } = [];

    /// <summary>Gets the skills and servers that match the search.</summary>
    public ToolViewModel[] Tools
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = [];

    /// <summary>Gets the skills and servers the user asks for.</summary>
    public ObservableCollection<ToolViewModel> PickedTools { get; } = [];

    /// <summary>Gets a value indicating whether the user asks for a skill or server.</summary>
    public bool HasTools => PickedTools.Count > 0;

    /// <summary>Gets or sets the search for skills and servers.</summary>
    public string Search
    {
        get;
        set
        {
            if (Set(ref field, value ?? string.Empty))
            {
                Filter();
            }
        }
    } = string.Empty;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => Clear();

    /// <summary>Builds a catalogue without touching the draft or the tools window search.</summary>
    /// <param name="nodes">Available agents.</param>
    /// <param name="onChanged">Selection callback.</param>
    /// <returns>The grouped tools.</returns>
    internal static SortedDictionary<string, ToolViewModel> CollectTools(List<NodeViewModel> nodes, Action onChanged)
    {
        var tools = new SortedDictionary<string, ToolViewModel>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            foreach (var server in node.Agent.Servers)
            {
                AddTool(tools, onChanged, server, isServer: true, node.FullName);
            }

            foreach (var skill in node.Agent.Skills)
            {
                AddTool(tools, onChanged, skill.Name, isServer: false, node.FullName);
            }
        }

        return tools;
    }

    /// <summary>Returns the prompt or a request to inspect files sent on their own.</summary>
    /// <returns>The instruction to send.</returns>
    internal string GetPrompt()
    {
        var text = Prompt.Trim();
        if (References.Count > 0)
        {
            var prompt = new StringBuilder(text);
            foreach (var reference in References)
            {
                if (prompt.Length > 0)
                {
                    _ = prompt.Append("\n\n");
                }

                _ = prompt.Append(reference.Preview);
            }

            return prompt.ToString();
        }

        return text.Length == 0 && HasAttachments ? "Review the attached files and describe what you find." : text;
    }

    /// <summary>Adds a file.</summary>
    /// <param name="path">The file.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void AddFile(string path) => Add(path, isTemporary: false);

    /// <summary>Copies an accepted WAV into the temporary attachment store.</summary>
    /// <param name="source">Reviewed WAV.</param>
    internal void AttachVoice(string source)
    {
        var path = CreatePath("voice", ".wav");
        File.Copy(source, path);
        try
        {
            Add(path, isTemporary: true);
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    /// <summary>Adds a picture from the clipboard.</summary>
    /// <param name="picture">The picture.</param>
    internal void AddPicture(Bitmap picture)
    {
        var path = CreatePath(nameof(picture), ".png");
        picture.Save(path, PngBitmapEncoderOptions.Default);
        Add(path, isTemporary: true);
    }

    /// <summary>Takes text from the clipboard. Long text becomes a file.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Whether it became a file.</returns>
    internal bool TryAddText(string text)
    {
        if (text.Length < LongText || DraftSecrets.Contains(text) || LooksLikeMarkdown(text))
        {
            return false;
        }

        var path = CreatePath(nameof(text), ".txt");
        File.WriteAllText(path, text);
        Add(path, isTemporary: true);
        return true;
    }

    /// <summary>Adds a suggestion alongside any previous choices.</summary>
    /// <param name="name">An advertised provider name.</param>
    internal void PickTool(string name)
    {
        if (_tools.TryGetValue(ToolFamily.GetKey(name), out var tool))
        {
            tool.IsPicked = true;
        }
    }

    /// <summary>Lists the skills and servers of nodes. What the user picked stays picked while a node has it.</summary>
    /// <param name="nodes">The nodes.</param>
    internal void ShowTools(List<NodeViewModel> nodes)
    {
        var picked = ListPicked();
        _tools = CollectTools(nodes, OnPicked);
        PickedTools.Clear();
        foreach (var name in picked)
        {
            if (_tools.TryGetValue(ToolFamily.GetKey(name), out var tool))
            {
                tool.IsPicked = true;
            }
        }

        Filter();
        OnPicked();
    }

    /// <summary>Lists the skills and servers the user asks for, with every name that nodes have for them.</summary>
    /// <returns>The names.</returns>
    internal string[] ListPicked()
    {
        var names = new List<string>();
        foreach (var tool in PickedTools)
        {
            names.AddRange(tool.Names);
        }

        return [.. names];
    }

    /// <summary>Sends the files to hosts.</summary>
    /// <param name="links">The hosts.</param>
    /// <returns>What the prompt says about the files.</returns>
    internal async Task<Attachment[]> SendFilesAsync(List<NodeLink> links)
    {
        ValidateSecrets();
        var sent = new Attachment[Attachments.Count];
        for (var index = 0; index < sent.Length; index++)
        {
            sent[index] = await Attachments[index].SendAsync(links, CancellationToken.None);
        }

        return sent;
    }

    /// <summary>Starts an empty prompt.</summary>
    internal void Clear()
    {
        Prompt = string.Empty;
        Device = null;
        References.Clear();
        IsGoal = false;
        SharedMemory = false;
        AllowCloudMemory = false;
        foreach (var attachment in Attachments)
        {
            attachment.Dispose();
        }

        Attachments.Clear();
        Raise(nameof(HasAttachments));
    }

    /// <summary>Keeps rich drafts editable even when long plain pastes normally become attachments.</summary>
    /// <param name="text">Clipboard or drop text.</param>
    /// <returns>Whether the text contains common Markdown syntax.</returns>
    private static bool LooksLikeMarkdown(string text)
    {
        foreach (var line in text.AsSpan().EnumerateLines())
        {
            var value = line.TrimStart();
            if (value is ['#' or '|', ..] or ['>' or '-' or '*' or '+', ' ', ..] or ['~', '~', '~', ..] or ['1', '.', ' ', ..])
            {
                return true;
            }
        }

        return HasInlineFormatting(text);
    }

    /// <summary>Recognises inline emphasis, links and code.</summary>
    /// <param name="text">The pasted text.</param>
    /// <returns>Whether to keep it inline.</returns>
    private static bool HasInlineFormatting(string text) => text.Contains('`') || text.Contains("**", StringComparison.Ordinal)
        || text.Contains("](", StringComparison.Ordinal) || text.Contains("__", StringComparison.Ordinal);

    /// <summary>Notes that a node has a skill or server.</summary>
    /// <param name="tools">Catalogue being built.</param>
    /// <param name="onChanged">Selection callback.</param>
    /// <param name="name">The name.</param>
    /// <param name="isServer">Whether it is a server.</param>
    /// <param name="node">The node and its computer.</param>
    private static void AddTool(SortedDictionary<string, ToolViewModel> tools, Action onChanged, string name, bool isServer, string node)
    {
        var key = ToolFamily.GetKey(name);
        if (!tools.TryGetValue(key, out var tool))
        {
            tool = new(onChanged);
            tools.Add(key, tool);
        }

        tool.Add(name, ToolFamily.GetShortName(name), isServer, node);
    }

    /// <summary>Adds a file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="isTemporary">Whether to delete it afterwards.</param>
    private void Add(string path, bool isTemporary)
    {
        Attachments.Add(new(path, isTemporary, Remove));
        Raise(nameof(HasAttachments));
    }

    /// <summary>Removes a file.</summary>
    /// <param name="attachment">The file.</param>
    private void Remove(AttachmentViewModel attachment)
    {
        _ = Attachments.Remove(attachment);
        attachment.Dispose();
        Raise(nameof(HasAttachments));
    }

    /// <summary>Creates the path for something from the clipboard.</summary>
    /// <param name="name">What it is.</param>
    /// <param name="extension">The end of the name.</param>
    /// <returns>The path.</returns>
    private string CreatePath(string name, string extension)
    {
        PrivateFile.CreateFolder(folder);
        return Path.Combine(folder, $"{name}-{TimeProvider.System.GetLocalNow():HHmmss-fff}{extension}");
    }

    /// <summary>Applies the search.</summary>
    private void Filter()
    {
        var found = new List<ToolViewModel>();
        foreach (var tool in _tools.Values)
        {
            if (tool.Matches(Search))
            {
                found.Add(tool);
            }
        }

        Tools = [.. found];
    }

    /// <summary>Lists what the user picked.</summary>
    private void OnPicked()
    {
        PickedTools.Clear();
        foreach (var tool in _tools.Values)
        {
            if (tool.IsPicked)
            {
                PickedTools.Add(tool);
            }
        }

        Raise(nameof(HasTools));
    }
}
