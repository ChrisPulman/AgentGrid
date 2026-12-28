// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.Node;

/// <summary>Manages named local targets without copying owner credentials.</summary>
internal static partial class TaskProfiles
{
    /// <summary>Project command.</summary>
    private const string Project = "project";

    /// <summary>Environment command.</summary>
    private const string EnvironmentKind = "environment";

    /// <summary>Profile identity option.</summary>
    private const string NameOption = "--name";

    /// <summary>List operation.</summary>
    private const string ListAction = "list";

    /// <summary>Save operation.</summary>
    private const string SetAction = "set";

    /// <summary>Inspect operation.</summary>
    private const string ShowAction = "show";

    /// <summary>Select operation.</summary>
    private const string SelectAction = "select";

    /// <summary>Delete operation.</summary>
    private const string RemoveAction = "remove";

    /// <summary>Pair operation.</summary>
    private const string PairAction = "pair";

    /// <summary>Forget operation.</summary>
    private const string ForgetAction = "forget";

    /// <summary>Local forwarding option.</summary>
    private const string RelayPortOption = "--relay-port";

    /// <summary>Number of words per option.</summary>
    private const int PairSize = 2;

    /// <summary>Executes one local profile operation.</summary>
    /// <param name="args">Command words starting with project or environment.</param>
    /// <param name="output">JSON destination.</param>
    /// <param name="folder">Optional isolated profile directory.</param>
    /// <param name="input">Optional ticket source.</param>
    /// <param name="cancellationToken">Stops pairing.</param>
    /// <returns>The process result.</returns>
    /// <exception cref="ArgumentException">The command is invalid.</exception>
    internal static async Task<int> RunAsync(string[] args, TextWriter output, string? folder = null, TextReader? input = null, CancellationToken cancellationToken = default)
    {
        var (values, action, name) = Parse(args);
        var store = new TaskProfilesStore(folder);
        await using var lease = store.Lease();
        var data = store.Load();
        var next = action == PairAction
            ? await PairAsync(store, data, name, values, input ?? Console.In, cancellationToken).ConfigureAwait(false)
            : Mutate(store, data, args[0], action, name, values);
        if (action is SetAction or SelectAction or RemoveAction or ForgetAction)
        {
            store.Save(next);
        }

        var reply = Reply(next, args[0], action, name);
        await output.WriteLineAsync(JsonSerializer.Serialize(reply, TaskProfilesJson.Default.TaskProfilesReply).AsMemory(), cancellationToken).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Resolves a credential file from a named environment or the existing variable.</summary>
    /// <param name="environment">Explicit environment, or an empty string for the selected environment.</param>
    /// <param name="folder">Optional isolated profile directory.</param>
    /// <returns>The credential path.</returns>
    /// <exception cref="ArgumentException">The environment is missing.</exception>
    internal static string EndpointPath(string? environment, string? folder = null)
    {
        var data = new TaskProfilesStore(folder).Load();
        var name = string.IsNullOrEmpty(environment) ? data.Environment : environment;
        if (name.Length != 0)
        {
            return Array.Find(data.Environments, item => item.Name == name)?.Config
                ?? throw new ArgumentException("The named environment does not exist.");
        }

        var path = Environment.GetEnvironmentVariable("AGENTGRID_TASK_CONFIG");
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return path;
    }

    /// <summary>Fills omitted target fields using the explicit or selected project.</summary>
    /// <param name="options">Parsed command.</param>
    /// <param name="folder">Optional isolated profile directory.</param>
    /// <returns>The resolved command.</returns>
    /// <exception cref="ArgumentException">The project is missing.</exception>
    internal static TaskOptions Apply(TaskOptions options, string? folder = null)
    {
        if (options.Project.Length == 0 && options.Directory.Length != 0 && options.Installation.Length != 0)
        {
            return options;
        }

        var data = new TaskProfilesStore(folder).Load();
        var name = options.Project.Length == 0 ? data.Project : options.Project;
        if (name.Length == 0)
        {
            return options;
        }

        var project = Array.Find(data.Projects, item => item.Name == name)
            ?? throw new ArgumentException("The named project does not exist.");
        return Fill(options, project);
    }

    /// <summary>Recognizes bounded profile names.</summary>
    /// <param name="name">Proposed identity.</param>
    /// <returns>Whether the identity is supported.</returns>
    internal static bool ValidName(string name)
    {
        const int maximum = 80;
        if (name.Length is 0 or > maximum)
        {
            return false;
        }

        foreach (var value in name)
        {
            if (!char.IsAsciiLetterOrDigit(value) && value is not ('-' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Validates one profile command before acquiring storage.</summary>
    /// <param name="args">Command words.</param>
    /// <returns>The parsed command values.</returns>
    /// <exception cref="ArgumentException">The command is invalid.</exception>
    private static (Dictionary<string, string> Values, string Action, string Name) Parse(string[] args)
    {
        if (args.Length < PairSize || args[0] is not (Project or EnvironmentKind))
        {
            throw new ArgumentException("Use task project or environment with list, show, set, select or remove.");
        }

        var values = Values(args);
        var action = args[1];
        if (!SupportedAction(action))
        {
            throw new ArgumentException("Choose list, show, set, select or remove.");
        }

        var name = values.GetValueOrDefault(NameOption, string.Empty);
        if (action == ListAction ? values.Count != 0 : !ValidName(name))
        {
            throw new ArgumentException("Supply --name using 1 to 80 letters, digits, dashes or underscores.");
        }

        ValidateOperation(args[0], action, values);
        return (values, action, name);
    }

    /// <summary>Checks options specific to one profile operation.</summary>
    /// <param name="kind">Profile kind.</param>
    /// <param name="action">Operation.</param>
    /// <param name="values">Supplied options.</param>
    /// <exception cref="ArgumentException">The operation is invalid.</exception>
    private static void ValidateOperation(string kind, string action, Dictionary<string, string> values)
    {
        if (action is PairAction or ForgetAction && kind != EnvironmentKind)
        {
            throw new ArgumentException("Pair and forget apply only to environments.");
        }

        if (action == PairAction)
        {
            ValidatePair(values);
        }
        else if (action != SetAction && values.Count > 1)
        {
            throw new ArgumentException("This operation accepts only --name.");
        }
    }

    /// <summary>Recognizes the supported operations.</summary>
    /// <param name="action">Operation name.</param>
    /// <returns>Whether the operation is supported.</returns>
    private static bool SupportedAction(string action) => action is ListAction or ShowAction or SetAction or SelectAction or RemoveAction or PairAction or ForgetAction;

    /// <summary>Fills omitted values using one project profile.</summary>
    /// <param name="options">Command values.</param>
    /// <param name="project">Project defaults.</param>
    /// <returns>The merged values.</returns>
    private static TaskOptions Fill(TaskOptions options, TaskProjectProfile project) =>
        options with
        {
            Project = project.Name,
            Directory = options.Directory.Length == 0 ? project.Directory : options.Directory,
            Installation = options.Installation.Length == 0 ? project.Installation : options.Installation,
            Model = options.Model.Length == 0 ? project.Model : options.Model,
            Environment = options.Environment.Length == 0 ? project.Environment : options.Environment,
        };

    /// <summary>Validates command option pairs.</summary>
    /// <param name="args">Command words.</param>
    /// <returns>The options.</returns>
    /// <exception cref="ArgumentException">An option is unsupported or repeated.</exception>
    private static Dictionary<string, string> Values(string[] args)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = PairSize; i < args.Length; i += PairSize)
        {
            if (i + 1 == args.Length || !SupportedOption(args[i])
                || !result.TryAdd(args[i], args[i + 1]))
            {
                throw new ArgumentException("Use unique name and value pairs.");
            }
        }

        return result;
    }

    /// <summary>Recognizes profile option names.</summary>
    /// <param name="option">Option name.</param>
    /// <returns>Whether the option exists.</returns>
    private static bool SupportedOption(string option) => option is NameOption or "--directory" or "--installation" or "--model" or "--environment" or "--config" or RelayPortOption;
}
