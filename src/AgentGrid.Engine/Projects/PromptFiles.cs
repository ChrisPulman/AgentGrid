// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Projects;

/// <summary>Puts the files of a prompt where agents can read them under their own names.</summary>
/// <param name="folder">The folder for the files of all tasks.</param>
/// <param name="files">The files.</param>
/// <param name="timeProvider">Tells how old a file is.</param>
internal sealed class PromptFiles(string folder, FileStore files, TimeProvider timeProvider)
{
    /// <summary>How long the files are kept, so that a conversation can come back to them.</summary>
    private static readonly TimeSpan KeepTime = TimeSpan.FromDays(7);

    /// <summary>Places the files and names them in the prompt.</summary>
    /// <param name="request">The run.</param>
    /// <returns>The run with the paths.</returns>
    internal RunRequest Place(RunRequest request)
    {
        if (request.Attachments.Length == 0)
        {
            return request;
        }

        var owner = request.TaskId == Guid.Empty ? request.RunId : request.TaskId;
        var target = Path.Combine(Path.GetFullPath(folder), owner.ToString("N"));
        PrivateFile.CreateFolder(target);
        var paths = new string[request.Attachments.Length];
        var prompt = new StringBuilder(request.Prompt).AppendLine().AppendLine().AppendLine("# Attached files");
        for (var index = 0; index < paths.Length; index++)
        {
            var attachment = request.Attachments[index];
            _ = files.GetPath(attachment.Hash);
            var contentFolder = Path.Combine(target, attachment.Hash);
            PrivateFile.CreateFolder(contentFolder);
            paths[index] = Path.Combine(contentFolder, CreateName(attachment.Name, paths.AsSpan(0, index)));
            Copy(attachment.Hash, paths[index]);
            _ = prompt.Append("- ").AppendLine(paths[index]);
        }

        return request with { Files = paths, Prompt = prompt.ToString() };
    }

    /// <summary>Deletes files that are too old to matter.</summary>
    internal void CleanUp()
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        var oldest = timeProvider.GetUtcNow().UtcDateTime - KeepTime;
        foreach (var owner in new DirectoryInfo(folder).EnumerateDirectories())
        {
            if (owner.LastWriteTimeUtc < oldest)
            {
                owner.Delete(recursive: true);
            }
        }
    }

    /// <summary>Chooses a name that no other file of the prompt has. Two pasted images often have the same one.</summary>
    /// <param name="wanted">The name of the file on the user's computer.</param>
    /// <param name="others">The paths of the other files.</param>
    /// <returns>The name.</returns>
    private static string CreateName(string wanted, ReadOnlySpan<string> others)
    {
        var name = Path.GetFileName(wanted.Replace('\\', '/'));
        foreach (var character in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(character, '_');
        }

        name = name.Trim('.', ' ');
        name = name.Length > 0 ? name : "file";
        foreach (var other in others)
        {
            if (string.Equals(Path.GetFileName(other), name, StringComparison.OrdinalIgnoreCase))
            {
                return $"{others.Length + 1}-{name}";
            }
        }

        return name;
    }

    /// <summary>Copies a file. Another agent on this task may be reading the same copy.</summary>
    /// <param name="hash">The hash of its content.</param>
    /// <param name="path">The copy.</param>
    private void Copy(string hash, string path)
    {
        if (File.Exists(path))
        {
            return;
        }

        var part = $"{path}.{Guid.NewGuid():N}";
        files.CopyTo(hash, part);
        File.Move(part, path, overwrite: true);
    }
}
