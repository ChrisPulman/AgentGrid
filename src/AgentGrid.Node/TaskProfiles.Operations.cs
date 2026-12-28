// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Node;

/// <summary>Edits and renders profile snapshots.</summary>
internal static partial class TaskProfiles
{
    /// <summary>Adds or replaces a named target.</summary>
    /// <param name="data">Current snapshot.</param>
    /// <param name="kind">Target kind.</param>
    /// <param name="name">Identity.</param>
    /// <param name="values">Validated options.</param>
    /// <returns>The replacement snapshot.</returns>
    /// <exception cref="ArgumentException">A required field is missing.</exception>
    private static TaskProfilesData Set(TaskProfilesData data, string kind, string name, Dictionary<string, string> values)
    {
        if (kind == EnvironmentKind)
        {
            return SetEnvironment(data, name, values);
        }

        if (values.ContainsKey("--config"))
        {
            throw new ArgumentException("A project does not accept --config.");
        }

        var directory = Required(values, "--directory");
        var installation = Required(values, "--installation");
        var model = values.GetValueOrDefault("--model", string.Empty);
        var environment = values.GetValueOrDefault("--environment", string.Empty);
        if (environment.Length != 0 && !Array.Exists(data.Environments, item => item.Name == environment))
        {
            throw new ArgumentException("Register the project's environment before assigning it.");
        }

        const int maximumModel = 256;
        if (model.Length > maximumModel || ContainsControl(model))
        {
            throw new ArgumentException("The model name is invalid.");
        }

        var project = new TaskProjectProfile(name, directory, installation, model, environment);
        return data with { Projects = [.. Array.FindAll(data.Projects, item => item.Name != name), project] };
    }

    /// <summary>Registers a reference to an existing credential file.</summary>
    /// <param name="data">Current snapshot.</param>
    /// <param name="name">Identity.</param>
    /// <param name="values">Validated command options.</param>
    /// <returns>The replacement snapshot.</returns>
    /// <exception cref="ArgumentException">The credential path is missing.</exception>
    private static TaskProfilesData SetEnvironment(TaskProfilesData data, string name, Dictionary<string, string> values)
    {
        if (values.Count != PairSize || !values.TryGetValue("--config", out var config) || !Path.IsPathFullyQualified(config) || !File.Exists(config))
        {
            throw new ArgumentException("Environment set requires --name and --config pointing to an existing absolute owner credential file.");
        }

        var entry = new TaskEnvironmentProfile(name, Path.GetFullPath(config));
        return data with { Environments = [.. Array.FindAll(data.Environments, item => item.Name != name), entry] };
    }

    /// <summary>Selects or removes an existing profile.</summary>
    /// <param name="data">Current snapshot.</param>
    /// <param name="kind">Target kind.</param>
    /// <param name="name">Identity.</param>
    /// <param name="remove">Whether to delete it.</param>
    /// <returns>The replacement snapshot.</returns>
    /// <exception cref="ArgumentException">A target is unknown or referenced.</exception>
    private static TaskProfilesData Change(TaskProfilesData data, string kind, string name, bool remove)
    {
        _ = Reply(data, kind, ShowAction, name);
        if (kind == Project)
        {
            var selected = data.Project == name ? string.Empty : data.Project;
            return remove
                ? data with { Projects = Array.FindAll(data.Projects, item => item.Name != name), Project = selected }
                : data with { Project = name };
        }

        if (remove && Array.Exists(data.Projects, item => item.Environment == name))
        {
            throw new ArgumentException("Update or remove projects referencing this environment before removing it.");
        }

        var selectedEnvironment = data.Environment == name ? string.Empty : data.Environment;
        return remove
            ? data with { Environments = Array.FindAll(data.Environments, item => item.Name != name), Environment = selectedEnvironment }
            : data with { Environment = name };
    }

    /// <summary>Builds a stable credential-free response.</summary>
    /// <param name="data">Stored targets.</param>
    /// <param name="kind">Target kind.</param>
    /// <param name="action">Operation.</param>
    /// <param name="name">Identity.</param>
    /// <returns>The response.</returns>
    /// <exception cref="ArgumentException">A requested profile is absent.</exception>
    private static TaskProfilesReply Reply(TaskProfilesData data, string kind, string action, string name)
    {
        var projects = kind == Project ? data.Projects : [];
        var environments = kind == EnvironmentKind ? data.Environments : [];
        if (action != ListAction && action != RemoveAction)
        {
            projects = Array.FindAll(projects, item => item.Name == name);
            environments = Array.FindAll(environments, item => item.Name == name);
            if (projects.Length + environments.Length == 0)
            {
                throw new ArgumentException("The named profile does not exist.");
            }
        }

        return new(kind, action, kind == Project ? data.Project : data.Environment, projects, environments);
    }

    /// <summary>Reads a bounded nonempty target field.</summary>
    /// <param name="values">Command options.</param>
    /// <param name="option">Required option.</param>
    /// <returns>The value.</returns>
    /// <exception cref="ArgumentException">The field is missing or malformed.</exception>
    private static string Required(Dictionary<string, string> values, string option)
    {
        const int maximum = 4096;
        var value = values.GetValueOrDefault(option, string.Empty);
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximum || ContainsControl(value))
        {
            throw new ArgumentException("Supply a bounded, nonempty directory and installation.");
        }

        return value;
    }

    /// <summary>Detects control characters without allocating an iterator.</summary>
    /// <param name="value">The text to inspect.</param>
    /// <returns>Whether a control character is present.</returns>
    private static bool ContainsControl(string value)
    {
        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                return true;
            }
        }

        return false;
    }
}
