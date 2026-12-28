// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.App.Services;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.ViewModels;

/// <summary>Includes reviewed text files through providers' existing text-answer support.</summary>
internal sealed partial class QuestionViewModel
{
    /// <summary>The reviewed immutable text attachment.</summary>
    private string _fileText = string.Empty;

    /// <summary>Local policy target, never included in the transmitted answer.</summary>
    private string _filePath = string.Empty;

    /// <summary>The time after which the selection must be reviewed again.</summary>
    private DateTimeOffset _fileExpiry;

    /// <summary>Gets feedback about the file selection.</summary>
    public string FileStatus { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether a reviewed file has not expired.</summary>
    public bool HasValidFiles => _fileText.Length == 0 || _fileExpiry > FileClock.GetUtcNow();

    /// <summary>Gets the reviewed file text.</summary>
    public string FilePreview { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the reviewed attachment name without its local directory.</summary>
    public string FileName => Path.GetFileName(_filePath);

    /// <summary>Gets or sets the clock for the reviewed file selection.</summary>
    internal TimeProvider FileClock { get; set; } = TimeProvider.System;

    /// <summary>Gets or sets the local owner's project policy store.</summary>
    internal ProjectPolicies ReplyPolicies { get; set; } = ProjectPolicies.Owner;

    /// <summary>Rechecks retention at the explicit send boundary.</summary>
    /// <returns>Whether the preview is still current.</returns>
    internal bool ValidateFiles()
    {
        if (HasValidFiles)
        {
            try
            {
                CheckPolicy(_filePath);
                return true;
            }
            catch (Exception exception) when (exception is InvalidDataException or UnauthorizedAccessException or IOException)
            {
                FileStatus = "Project policy could not approve this attachment. Remove it or check the policy. Your answer is preserved.";
            }
        }
        else
        {
            FileStatus = "The file preview expired. Select the file again or remove it before sending. Your answer is preserved.";
        }

        IsAnswered = false;
        Raise(nameof(CanAnswer));
        return false;
    }

    /// <summary>Reads a small UTF-8 text file without submitting an answer.</summary>
    /// <param name="path">The explicitly selected file.</param>
    /// <exception cref="IOException">The selected file does not meet the reply policy.</exception>
    internal void AttachTextFile(string path)
    {
        try
        {
            if (!IsQuestion)
            {
                throw new IOException("Permission requests cannot carry reply files.");
            }

            var full = Path.GetFullPath(path);
            CheckPolicy(full);
            _fileText = TextReference.Read(full, out var preview);
            FilePreview = preview;
            _filePath = full;
            _fileExpiry = FileClock.GetUtcNow().AddHours(1);
            FileStatus = "Included as text when you send. This preview expires in one hour.";
            ShowFiles();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DecoderFallbackException or InvalidDataException)
        {
            FileStatus = exception.Message;
        }
    }

    /// <summary>Removes the file while retaining the answer.</summary>
    internal void RemoveReplyFile()
    {
        _fileText = string.Empty;
        _filePath = string.Empty;
        FilePreview = string.Empty;
        FileStatus = string.Empty;
        ShowFiles();
    }

    /// <summary>Enforces local project restrictions before reading and again before sending.</summary>
    /// <param name="path">Absolute path to the previewed source.</param>
    /// <exception cref="IOException">Local policy forbids sending the selected file.</exception>
    private void CheckPolicy(string path)
    {
        if (path.Length == 0 || Approval.ProjectId == Guid.Empty)
        {
            return;
        }

        foreach (var policy in ReplyPolicies.Read())
        {
            if (policy.ProjectId == Approval.ProjectId && policy.Evaluate("path", path) == ProjectPolicyRule.Deny)
            {
                throw new IOException("The local project policy denies this file. Your answer is preserved.");
            }
        }
    }

    /// <summary>Adds only a current reviewed selection.</summary>
    /// <param name="answer">The typed or selected answer.</param>
    /// <returns>The bounded textual answer.</returns>
    private string WithFiles(string answer) => HasValidFiles && _fileText.Length > 0 ? $"{answer}\n\n{_fileText}" : answer;

    /// <summary>Invalidates a prior decision after changing its attachment.</summary>
    private void ShowFiles()
    {
        IsAnswered = false;
        Raise(nameof(CanAnswer));
        Raise(nameof(FileName));
    }
}
