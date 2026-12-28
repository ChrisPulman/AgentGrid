// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Node;

/// <summary>The validated task command.</summary>
/// <param name="Action">The operation.</param>
/// <param name="Id">The stable identifier.</param>
/// <param name="Installation">The installed agent.</param>
/// <param name="Directory">The host working directory.</param>
/// <param name="Permission">The requested access.</param>
internal sealed record TaskOptions(string Action, Guid Id, string Installation, string Directory, PermissionLevel Permission)
{
    /// <summary>The submission command.</summary>
    internal const string Submit = "submit";

    /// <summary>The number of words in an option pair.</summary>
    private const int PairWords = 2;

    /// <summary>Gets the project alias.</summary>
    internal string Project { get; init; } = string.Empty;

    /// <summary>Gets the connection alias.</summary>
    internal string Environment { get; init; } = string.Empty;

    /// <summary>Gets the provider model.</summary>
    internal string Model { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether to retain an orchestrated conversation.</summary>
    internal bool Thread { get; init; }

    /// <summary>Gets a value indicating whether task memory is enabled.</summary>
    internal bool SharedMemory { get; init; }

    /// <summary>Gets a value indicating whether memory may be exported to cloud agents.</summary>
    internal bool AllowCloudMemory { get; init; }

    /// <summary>Validates the command before credentials or standard input are read.</summary>
    /// <param name="args">The command words.</param>
    /// <param name="environment">Explicit connection alias.</param>
    /// <returns>The validated request.</returns>
    /// <exception cref="ArgumentException">The command is invalid.</exception>
    internal static TaskOptions Parse(string[] args, string environment = "")
    {
        if (args.Length == 0 || args[0] is not (Submit or "status" or "events" or "cancel"))
        {
            throw new ArgumentException("Use task submit, status, events or cancel with --id <uuid>.");
        }

        var values = ReadValues(args);
        if (!Guid.TryParse(values.GetValueOrDefault("--id"), out var id) || id == Guid.Empty)
        {
            throw new ArgumentException("Supply a nonempty UUID with --id and reuse it when retrying.");
        }

        var installation = values.GetValueOrDefault("--installation", string.Empty);
        var directory = values.GetValueOrDefault("--directory", string.Empty);
        var permission = ReadPermission(values.GetValueOrDefault("--permission", "ReadOnly"));
        var shared = ReadFlag(values, "--shared-memory");
        var cloud = ReadFlag(values, "--allow-cloud-memory");
        if (cloud && !shared)
        {
            throw new ArgumentException("Cloud memory requires --shared-memory true.");
        }

        var options = new TaskOptions(args[0], id, installation, directory, permission)
        {
            SharedMemory = shared,
            AllowCloudMemory = cloud,
            Thread = ReadFlag(values, "--thread"),
            Project = values.GetValueOrDefault("--project", string.Empty),
            Environment = environment,
            Model = values.GetValueOrDefault("--model", string.Empty),
        };
        options = Resolve(options);

        ValidateTarget(args[0], values.Count, options.Installation, options.Directory);
        return options;
    }

    /// <summary>Resolves submit targets without touching profiles on status requests.</summary>
    /// <param name="options">Command options.</param>
    /// <returns>The resolved command.</returns>
    private static TaskOptions Resolve(TaskOptions options) => options.Action == Submit ? TaskProfiles.Apply(options) : options;

    /// <summary>Reads an explicit boolean consent.</summary>
    /// <param name="values">The options.</param>
    /// <param name="name">The flag.</param>
    /// <returns>The consent, false when omitted.</returns>
    /// <exception cref="ArgumentException">The value is not boolean.</exception>
    private static bool ReadFlag(Dictionary<string, string> values, string name)
    {
        if (!values.TryGetValue(name, out var value))
        {
            return false;
        }

        return bool.TryParse(value, out var enabled) ? enabled : throw new ArgumentException("Memory flags require true or false.");
    }

    /// <summary>Reads option pairs.</summary>
    /// <param name="args">The command words.</param>
    /// <returns>The option values.</returns>
    /// <exception cref="ArgumentException">An option is invalid.</exception>
    private static Dictionary<string, string> ReadValues(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 1; i < args.Length; i += PairWords)
        {
            if (i + 1 == args.Length
                || !Known(args[i]) || !values.TryAdd(args[i], args[i + 1]))
            {
                throw new ArgumentException("Options must be unique name and value pairs.");
            }
        }

        return values;
    }

    /// <summary>Recognizes options supported by task submission.</summary>
    /// <param name="name">Option name.</param>
    /// <returns>Whether the option is supported.</returns>
    private static bool Known(string name) =>
        name is "--id" or "--installation" or "--directory" or "--permission" or "--shared-memory" or "--allow-cloud-memory" or "--thread" or "--project" or "--model";

    /// <summary>Checks that the selected operation has its target.</summary>
    /// <param name="action">The operation.</param>
    /// <param name="count">The option count.</param>
    /// <param name="installation">The installed agent.</param>
    /// <param name="directory">The working directory.</param>
    /// <exception cref="ArgumentException">The target is invalid.</exception>
    private static void ValidateTarget(string action, int count, string installation, string directory)
    {
        if (action == Submit && (string.IsNullOrWhiteSpace(installation) || string.IsNullOrWhiteSpace(directory)))
        {
            throw new ArgumentException("Submission requires --installation and --directory on the host.");
        }

        if (action != Submit && count != 1)
        {
            throw new ArgumentException("This command accepts only --id.");
        }
    }

    /// <summary>Restricts automation to reviewed permission levels.</summary>
    /// <param name="permission">The requested level.</param>
    /// <returns>The permission.</returns>
    /// <exception cref="ArgumentException">The level is unsafe for this interface.</exception>
    private static PermissionLevel ReadPermission(string permission) => permission switch
    {
        "ReadOnly" => PermissionLevel.ReadOnly,
        "Supervised" => PermissionLevel.Supervised,
        _ => throw new ArgumentException("Task automation accepts ReadOnly or Supervised permission."),
    };
}
