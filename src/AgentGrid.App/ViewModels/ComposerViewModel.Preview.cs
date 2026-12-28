// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Security;

namespace AgentGrid.App.ViewModels;

/// <summary>Stages reviewed preview attachments before changing the draft.</summary>
internal sealed partial class ComposerViewModel
{
    /// <summary>Adds exactly the approved files to the unsent draft.</summary>
    /// <param name="text">The reviewed annotation.</param>
    /// <param name="files">Named attachment groups containing UTF-8 text or PNG frames.</param>
    internal void AddPreview(string text, IReadOnlyDictionary<string, byte[][]> files)
    {
        var paths = new List<string>();
        try
        {
            foreach (var (kind, items) in files)
            {
                var extension = kind is "screenshot" or "recording" ? ".png" : ".txt";
                for (var index = 0; index < items.Length; index++)
                {
                    var path = CreatePath($"preview-{kind}-{index + 1:D2}-{Guid.NewGuid():N}", extension);
                    paths.Add(path);
                    PrivateFile.Write(path, items[index]);
                }
            }
        }
        catch
        {
            foreach (var path in paths)
            {
                File.Delete(path);
            }

            throw;
        }

        foreach (var path in paths)
        {
            Add(path, isTemporary: true);
        }

        Prompt += $"\n\n{text}";
    }
}
