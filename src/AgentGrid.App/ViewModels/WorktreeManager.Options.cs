// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Edits reusable templates and preserves the original script snapshot of each checkout.</summary>
internal sealed partial class WorktreeManager
{
    /// <summary>Gets or sets whether a project-specific template is being edited.</summary>
    public bool ProjectOverride
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            try
            {
                ShowOptions(ChooseOptions(value));
                Status = value ? "Editing this project’s template." : "Editing defaults. Saving also clears this project’s override.";
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Status = error.Message;
            }
        }
    }

    /// <summary>Gets or sets the revision from which to branch.</summary>
    public string BaseRef { get; set => Set(ref field, value); } = "HEAD";

    /// <summary>Gets or sets whether to fetch origin first.</summary>
    public bool RefreshBase { get; set => Set(ref field, value); }

    /// <summary>Gets or sets setup source.</summary>
    public string Setup { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets teardown source.</summary>
    public string Teardown { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets named scripts.</summary>
    public string Scripts { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets newline-separated copy paths.</summary>
    public string Copies { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets newline-separated shared paths.</summary>
    public string Shares { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the selected worktree's script names.</summary>
    public string[] ScriptNames { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the named script selected for review.</summary>
    public string? ScriptName { get; set => Set(ref field, value); }

    /// <summary>Stores the reviewed template without running its scripts.</summary>
    internal void SaveOptions()
    {
        var options = Snapshot();
        var project = ProjectOverride;
        var message = project ? $"Use this template for new checkouts of {Root}?" : "Update defaults for all projects and remove this project’s override?";
        Confirm.Ask("Save worktree template?", message, "Save template", () => _ = RunAsync(_ =>
        {
            ValidateScripts(options.Scripts);
            _store.SaveOptions(project ? Root : string.Empty, options);
            if (!project)
            {
                _store.SaveOptions(Root, null);
            }

            Status = "Template saved. Existing checkouts keep their settings.";
            return Task.CompletedTask;
        }));
    }

    /// <summary>Validates unique named script definitions.</summary>
    /// <param name="source">One name and command per line.</param>
    /// <returns>The exact commands.</returns>
    /// <exception cref="IOException">A command is ambiguous or missing.</exception>
    private static Dictionary<string, string> ParseScripts(string source)
    {
        Dictionary<string, string> scripts = [with(StringComparer.OrdinalIgnoreCase)];
        using var reader = new StringReader(source);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var split = line.IndexOf('=');
            if (split <= 0 || string.IsNullOrWhiteSpace(line[..split]) || string.IsNullOrWhiteSpace(line[(split + 1)..]) || !scripts.TryAdd(line[..split].Trim(), line[(split + 1)..]))
            {
                throw new IOException("Enter one unique name=command per line.");
            }
        }

        return scripts;
    }

    /// <summary>Checks the named scripts before applying a template.</summary>
    /// <param name="source">The template definitions.</param>
    private static void ValidateScripts(string source) => _ = ParseScripts(source);

    /// <summary>Chooses the template for editing.</summary>
    /// <param name="project">Whether to prefer this project’s override.</param>
    /// <returns>The requested template.</returns>
    private WorktreeOptions ChooseOptions(bool project) => project ? _store.ProjectOptions(Root) ?? _store.DefaultOptions() : _store.DefaultOptions();

    /// <summary>Loads the active template.</summary>
    private void LoadOptions()
    {
        var project = _store.ProjectOptions(Root);
        ProjectOverride = project is not null;
        ShowOptions(project ?? _store.DefaultOptions());
    }

    /// <summary>Shows the template as editable text.</summary>
    /// <param name="options">The template.</param>
    private void ShowOptions(WorktreeOptions options)
    {
        BaseRef = options.BaseRef;
        RefreshBase = options.RefreshBase;
        Setup = options.Setup;
        Teardown = options.Teardown;
        Scripts = options.Scripts;
        Copies = options.Copies;
        Shares = options.Shares;
    }

    /// <summary>Captures the immutable configuration shown for approval.</summary>
    /// <returns>The captured options.</returns>
    private WorktreeOptions Snapshot() => new() { BaseRef = BaseRef.Trim(), RefreshBase = RefreshBase, Setup = Setup, Teardown = Teardown, Scripts = Scripts, Copies = Copies, Shares = Shares };

    /// <summary>Updates available actions when the checkout changes.</summary>
    /// <param name="source">The selected snapshot.</param>
    private void SelectScripts(string source)
    {
        try
        {
            ScriptNames = [.. ParseScripts(source).Keys];
        }
        catch (IOException error)
        {
            ScriptNames = [];
            Status = error.Message;
        }

        ScriptName = ScriptNames.Length > 0 ? ScriptNames[0] : null;
    }
}
