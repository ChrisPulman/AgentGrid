// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services.Workflows;

/// <summary>Stores workflow checkpoints in the private Master folder.</summary>
internal sealed class WorkflowStore
{
    /// <summary>Maximum size of the checkpoint file.</summary>
    private const int MaximumBytes = 16 * 1024 * 1024;

    /// <summary>Serializes local access to checkpoint snapshots.</summary>
    private static readonly Lock _gate = new();

    /// <summary>The checkpoint path.</summary>
    private readonly string _path;

    /// <summary>The cross-process coordination path.</summary>
    private readonly string _lockPath;

    /// <summary>The exact last observed checkpoint, or null for a missing file.</summary>
    private byte[]? _observed;

    /// <summary>Whether this instance has loaded or saved a snapshot.</summary>
    private bool _loaded;

    /// <summary>Initializes a new instance of the <see cref="WorkflowStore"/> class.</summary>
    /// <param name="folder">Private Master folder.</param>
    internal WorkflowStore(string folder)
    {
        var root = StoragePath.FullName(folder);
        CheckPath(root);
        PrivateFile.CreateFolder(root);
        _path = Path.Combine(root, "workflows.json");
        _lockPath = Path.Combine(root, "workflows.lock");
    }

    /// <summary>Loads the checkpoint and records its revision.</summary>
    /// <returns>The saved runs, or an empty array for a new store.</returns>
    /// <exception cref="IOException">The checkpoint is invalid, linked, or in use.</exception>
    internal WorkflowRun[] Load()
    {
        lock (_gate)
        {
            using var fileLock = Acquire();
            var (runs, bytes) = Read();
            _observed = bytes;
            _loaded = true;
            return runs;
        }
    }

    /// <summary>Saves the checkpoint only if the loaded revision is still current.</summary>
    /// <param name="runs">Complete replacement checkpoint.</param>
    /// <exception cref="IOException">The checkpoint changed, is invalid, linked, or in use.</exception>
    internal void Save(WorkflowRun[] runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        Validate(runs);
        WorkflowCheckpoint checkpoint = new(Guid.NewGuid(), runs);
        var next = JsonSerializer.SerializeToUtf8Bytes(checkpoint, WorkflowJson.Default.WorkflowCheckpoint);
        if (next.Length > MaximumBytes)
        {
            throw new IOException("Workflow checkpoints exceed the storage limit.");
        }

        lock (_gate)
        {
            using var fileLock = Acquire();
            var (_, current) = Read();
            if (!_loaded || !Equal(_observed, current))
            {
                throw new IOException("Workflows changed in another window. Reload them before saving.");
            }

            CheckPath(_path);
            PrivateFile.Write(_path, next);
            _observed = next;
        }
    }

    /// <summary>Compares missing files separately from present files.</summary>
    /// <param name="first">Observed content.</param>
    /// <param name="second">Current content.</param>
    /// <returns>Whether both snapshots match.</returns>
    private static bool Equal(byte[]? first, byte[]? second) =>
        first is null ? second is null : second is not null && first.AsSpan().SequenceEqual(second);

    /// <summary>Rejects paths that redirect to another location.</summary>
    /// <param name="path">A checkpoint or coordination path.</param>
    /// <exception cref="IOException">An existing component redirects access.</exception>
    private static void CheckPath(string path)
    {
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            var exists = Path.Exists(current);
            if (new FileInfo(current).LinkTarget is not null || (exists && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0))
            {
                throw new IOException("Workflow checkpoints must be stored without symbolic links.");
            }
        }
    }

    /// <summary>Checks the structure needed to safely resume saved runs.</summary>
    /// <param name="runs">Checkpoint data.</param>
    /// <exception cref="IOException">The checkpoint contains invalid fields.</exception>
    private static void Validate(WorkflowRun[] runs)
    {
        HashSet<Guid> ids = [];
        foreach (var run in runs)
        {
            if (run is null || run.Id == Guid.Empty || !ids.Add(run.Id) || !ValidRun(run))
            {
                throw new IOException("The workflow checkpoint contains invalid data.");
            }
        }
    }

    /// <summary>Checks the run cursor and its nested entries.</summary>
    /// <param name="run">Saved run.</param>
    /// <returns>Whether the run is structurally valid.</returns>
    private static bool ValidRun(WorkflowRun run) =>
        run.Name is not null && run.Template is not null && run.Steps is not null && run.Events is not null
        && run.Phase is not null && run.Detail is not null && run.Outcome is not null
        && ValidContents(run);

    /// <summary>Checks the nested checkpoint contents.</summary>
    /// <param name="run">Saved run.</param>
    /// <returns>Whether the contents are structurally valid.</returns>
    private static bool ValidContents(WorkflowRun run)
    {
        if (run.Index < 0 || run.Index >= run.Steps.Length || run.Attempt < 0 || !ValidTemplate(run.Template))
        {
            return false;
        }

        return ValidSteps(run.Steps) && ValidEvents(run.Events, run.Steps.Length);
    }

    /// <summary>Checks each saved step.</summary>
    /// <param name="steps">Plan steps.</param>
    /// <returns>Whether all step fields can safely be read.</returns>
    private static bool ValidSteps(WorkflowStep[] steps)
    {
        foreach (var step in steps)
        {
            if (step is null || step.Name is null || step.Prompt is null || step.Signal is null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks each saved transition.</summary>
    /// <param name="events">Timeline entries.</param>
    /// <param name="count">Number of steps.</param>
    /// <returns>Whether all transition fields can safely be read.</returns>
    private static bool ValidEvents(WorkflowEvent[] events, int count)
    {
        foreach (var item in events)
        {
            if (item is null || (uint)item.Index >= (uint)count || item.Phase is null || item.Detail is null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks a pinned task and all of its reference-valued fields.</summary>
    /// <param name="template">Saved task.</param>
    /// <returns>Whether its fields can safely be read.</returns>
    private static bool ValidTemplate(TaskRequest template) =>
        template.Prompt is not null && template.Orchestrators is not null && template.Workers is not null
        && template.SessionId is not null && template.History is not null && template.ProviderCommand is not null
        && template.Attachments is not null && template.Tools is not null && ValidTemplateContents(template);

    /// <summary>Checks nested task collections and optional project data.</summary>
    /// <param name="template">Saved task.</param>
    /// <returns>Whether its nested fields can safely be read.</returns>
    private static bool ValidTemplateContents(TaskRequest template)
    {
        if (!ValidProfiles(template.Orchestrators) || !ValidProfiles(template.Workers)
            || (template.Budget is not null && template.Budget.Currency is null)
            || (template.Project is not null && !ValidProject(template.Project)))
        {
            return false;
        }

        return ValidAttachments(template.Attachments) && ValidTools(template.Tools);
    }

    /// <summary>Checks saved attachment references.</summary>
    /// <param name="attachments">Pinned attachments.</param>
    /// <returns>Whether all attachment fields can safely be read.</returns>
    private static bool ValidAttachments(Attachment[] attachments)
    {
        foreach (var attachment in attachments)
        {
            if (attachment is null || attachment.Hash is null || attachment.Name is null || attachment.MediaType is null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks saved tool names.</summary>
    /// <param name="tools">Pinned tools.</param>
    /// <returns>Whether all names can safely be read.</returns>
    private static bool ValidTools(string[] tools)
    {
        foreach (var tool in tools)
        {
            if (tool is null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks profile references without requiring a selected agent.</summary>
    /// <param name="profiles">Pinned agents.</param>
    /// <returns>Whether all profile fields can safely be read.</returns>
    private static bool ValidProfiles(NodeProfile[] profiles)
    {
        foreach (var profile in profiles)
        {
            if (profile is null || profile.InstallationId is null || profile.Name is null || profile.Model is null
                || profile.Effort is null || profile.WorkingDirectory is null || profile.Instructions is null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks the optional project and its folder references.</summary>
    /// <param name="project">Pinned project.</param>
    /// <returns>Whether its fields can safely be read.</returns>
    private static bool ValidProject(ProjectInfo project)
    {
        if (project.Name is null || project.Remote is null || project.Folders is null)
        {
            return false;
        }

        foreach (var folder in project.Folders)
        {
            if (folder is null || folder.Path is null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Rejects duplicate JSON properties at every level.</summary>
    /// <param name="value">Current JSON value.</param>
    /// <exception cref="JsonException">A property is repeated.</exception>
    private static void UniqueFields(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            HashSet<string> names = [with(StringComparer.OrdinalIgnoreCase)];
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    throw new JsonException("Workflow fields must appear once.");
                }

                UniqueFields(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                UniqueFields(item);
            }
        }
    }

    /// <summary>Obtains the shared lock used by all workflow stores.</summary>
    /// <returns>An exclusive handle held through a read or write.</returns>
    private FileStream Acquire()
    {
        CheckPath(_lockPath);
        var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return new(_lockPath, options);
    }

    /// <summary>Reads and validates the checkpoint without replacing damaged data.</summary>
    /// <returns>The decoded runs and their exact bytes, or null bytes for a missing file.</returns>
    /// <exception cref="IOException">The checkpoint cannot be safely read.</exception>
    private (WorkflowRun[] Runs, byte[]? Bytes) Read()
    {
        CheckPath(_path);
        try
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length is <= 0 or > MaximumBytes)
            {
                throw new IOException("The workflow checkpoint is empty or exceeds the storage limit.");
            }

            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            using var document = JsonDocument.Parse(bytes);
            UniqueFields(document.RootElement);
            var checkpoint = JsonSerializer.Deserialize(bytes, WorkflowJson.Default.WorkflowCheckpoint) ?? throw new IOException("The workflow checkpoint cannot be null.");
            if (checkpoint.Revision == Guid.Empty || checkpoint.Runs is null)
            {
                throw new IOException("The workflow checkpoint is missing its revision or runs.");
            }

            Validate(checkpoint.Runs);
            return (checkpoint.Runs, bytes);
        }
        catch (FileNotFoundException)
        {
            return ([], null);
        }
        catch (JsonException error)
        {
            throw new IOException("The workflow checkpoint is invalid. Repair or restore it before saving.", error);
        }
    }

    /// <summary>A uniquely versioned durable workflow snapshot.</summary>
    /// <param name="Revision">Changes on every save.</param>
    /// <param name="Runs">The saved runs.</param>
    internal sealed record WorkflowCheckpoint(Guid Revision, WorkflowRun[] Runs);
}
