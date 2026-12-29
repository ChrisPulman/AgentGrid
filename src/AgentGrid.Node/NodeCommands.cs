// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using AgentGrid.Core;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;
using AgentGrid.Engine.Updates;
using AgentGrid.Node.Service;

namespace AgentGrid.Node;

/// <summary>Implements the commands of the node program.</summary>
internal static class NodeCommands
{
    /// <summary>The exit code of a command that is not known.</summary>
    private const int UsageError = 2;

    /// <summary>The help text.</summary>
    private const string Help = """
        AgentGrid node

          setup                     Set the node up by answering a few questions. Run it again to change something.
          run                       Run the node in this terminal.
          remote <guid-N> <port> <create|resume>
                                    Run an isolated loopback node until the remote session closes its input.
          install                   Start the node now and every time this computer starts.
          uninstall                 Stop the node and do not start it with this computer any more.
          startup                   Show whether the node starts with this computer.
          rights [administrator|user]
                                    Let agents use their owner's administrator rights. Programs may still require consent. Only for a node that is installed
                                    on Windows. Without a choice, it shows what they have now.
          headless [on|off]         Keep the installed Windows node outside interactive sessions. Omit the choice to show its mode.
          awake <when>              Keep this computer from sleeping: working (while agents work), always or never.
          updates <choice>          Let masters update this node: automatic, ask (you agree each time) or never.
          update                    Install the version that waits for you to agree.
          task <action> --id <uuid> Submit from stdin, status, events or cancel with JSON output. See docs/issue-11.md.
          task memory <action> --id <uuid> [--text <text>] [--confirm true]
                                    Task memory status, search, write or clear. Clear requires explicit confirmation.
          mcp                       Serve a session granted by the Master over standard input and output.
          browser status|inspect|navigate <url>|click <x> <y>|type|screenshot
                                    Control this session's browser. Type reads stdin; screenshot writes base64 JPEG.
          desktop status|invoke <id> Control this session's granted desktop.
          shared-tools allow|revoke [paired-master-name]  Manage project tool access for this Master.
          secrets allow <project-guid> <AGENTGRID_SECRET_NAME> <keychain|aws|op> <reference> <minutes> [master-name]
          secrets revoke <project-guid> <NAME> [master-name]
          secrets list <project-guid> [master-name]
                                    Register time-limited project credential references locally as the node owner.
          test-devices allow|revoke [paired-master-name]   Explicit node-local approval, including local access.
          test-devices status|frame|tap <x> <y>|swipe <x> <y> <x2> <y2>|portrait|landscape
                                    Control this session's granted device. Frame writes base64 PNG.
          task project|environment list|show|set|select|remove ...
          task environment pair --name NAME [--relay-port PORT]   Read the full one-use ticket from stdin.
          task environment forget --name NAME   Remove this local pairing. Revoke access separately on the node.
          task [--environment NAME] browse [--directory PATH]   List project folders on the paired node.
          task [--environment NAME] submit --id UUID --project NAME [--model MODEL] [--thread true]
          task thread list|show [--id UUID]
          task queue|follow-up --id UUID --order UUID   Read the next prompt from stdin.
          task worktree create --id UUID --directory SOURCE --target TARGET
          task result --id UUID --schema FILE
          task approval resolve ...   Requires separate approval credentials. See docs/cli-approvals.md.
          task submit ... --shared-memory true [--allow-cloud-memory true]
                                    Enable task memory, with separate consent for cloud export.
          terminal allow|revoke --directory <absolute-folder> [--master <paired-name>]
                                    Authorize or revoke terminal access locally for this exact project and Master. Omit --master for local access.
          terminal create --id <uuid> --directory <absolute-folder> [--shell <shell>] [--local true]
          terminal read|wait --id <uuid> [--cursor <number>] [--timeout <seconds>] [--local true]
          terminal send --id <uuid> --sequence <number> --text <raw-input>|--stdin true [--local true]
          terminal resize --id <uuid> --columns <20..300> --rows <5..100> [--local true]
          terminal close --id <uuid> [--local true]
                                    Use AGENTGRID_TERMINAL_CONFIG or --config <file> for a paired Master profile. Task credentials are never used.
          service allow|revoke --directory <absolute-folder> --port <number> [--master <paired-name>]
                                    Register or revoke an exact workspace service for the local or named Master.
          service list --directory <absolute-folder> [--master <paired-name>]
                                    List approved IPv4 loopback services currently listening on this node.
          service status            Show active loopback previews in this computer's Master profile.
          status                    Show the node's load and agents.
          agent list                List the agents of this machine.
          bundle                    Review and manage owner-approved project skill and MCP bundles.
          agent install [product]   Install an agent that is missing with its maker's own installer, or list the missing ones.
          agent update [name]       Install the newest version of an agent, or list which agents have a newer one.
          agent profile <codex|claude> <name> [path=<file>]  Create a disabled account profile.
          agent login <name>        Sign in, check the account, then use agent enable <name>.
          agent status <name>       Check the account in this profile.
          agent add <product> <name> [home=<folder>] [path=<file>] [args=<arguments>] [cloud=<environment>] [NAME=value]
                                    Add an agent, such as a second account with a settings folder of its own.
                                    Products: claude, codex, copilot, grok, opencode, antigravity, muse, pi, fx, kiro,
                                    other (any program that speaks the Agent Client Protocol), or a name from the registry.
                                    With cloud, Codex works in that environment of Codex Cloud, and Copilot (cloud=github) as the cloud agent of GitHub.
          agent registry [text]     Search the public registry of agents that speak the Agent Client Protocol.
          agent remove <name>       Remove an agent that was added.
          agent disable <name>      Keep an agent of this machine out of the grid.
          agent enable <name>       Use it again.
          limit agents <number>     Set how many agents may run at the same time.
          limit cpu <percent>       Set the processor load above which no agent starts.
          limit memory <megabytes>  Set the memory that always stays free.
          network                   Connect this computer with others wherever they are. Installs Tailscale when it is missing.
          cloud [name=<name>] [id=<identifier>]
                                    Run the node in the cloud environment of an agent. The agent there runs this command, also after a pause.
          cloud wait                Stay open while agents work there, so that the environment is not paused.
          firewall                  Show whether the firewall of this computer blocks others.
          firewall open [public]    Open it for the node; Windows may ask for administrator approval. Public also allows computers next to this
                                    one in a network that Windows does not trust.
          firewall close            Remove the rules of AgentGrid from Windows Firewall.
          pair [address]            Create a one-time code that lets a master use this node.
          masters                   List the masters that may use this node.
          revoke <name>             Remove one uniquely named Master.
          revoke --device ID        Revoke the device ID printed by masters.
          listen <address> [port]   Choose where masters can connect: 127.0.0.1 for this computer only, or 0.0.0.0.
          policy set <json-file>    Import owner project tool, path and network rules.
          policy preview <project-id> <tool|path|network> <target>
                                    Show the effective decision and enforcement support.
          settings effective [<project-guid> <absolute-folder>]
                                    Show the local node's effective managed settings and their sources.
          allow <level>             Set the most access a master may ask for: ReadOnly, Supervised, AutoEdit or Full.

        The node's own settings are in node.json. A master can tighten them but never loosen them.
        """;

    /// <summary>Runs a command.</summary>
    /// <param name="args">The command and its options.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static Task<int> RunAsync(string[] args, TextWriter output)
    {
        var command = args.Length > 0 ? args[0] : "help";
        var value = args.Length > 1 ? args[1] : string.Empty;
        var detail = args.Length > UsageError ? args[UsageError] : string.Empty;
        return command switch
        {
            "mcp" => McpCommand.RunAsync(args, Console.In, output),
            "browser" => BrowserCommand.RunConsoleAsync(args[1..], output),
            "desktop" => DesktopCommand.RunConsoleAsync(args[1..], output),
            "shared-tools" => SharedToolsCommand.RunAsync(args[1..], output),
            "secrets" => SecretCommand.RunAsync(args[1..], output),
            "test-devices" => TestDevicesCommand.RunOwnerOrConsoleAsync(args[1..], output),
            "remote" => RemoteCommand.RunAsync(args[1..], Console.In, output),
            "task" => TaskCommand.RunAsync(args[1..], Console.In, output),
            "terminal" => TerminalCommand.RunAsync(args[1..], Console.In, output),
            "policy" => ProjectPolicyCommand.RunAsync(args, output),
            "settings" => ManagedSettingsCommand.RunAsync(args[1..], output, AgentGridPaths.Node, CancellationToken.None),
            "run" => NodeRunner.RunAsync(value, output),
            "service" when ServicesCommand.Handles(value) => ServicesCommand.RunAsync(args[1..], output),
            "service" => ServiceManager.RunServiceAsync(value, args.Length > UsageError ? string.Join(' ', args[UsageError..]) : string.Empty),
            "setup" => new SetupWizard(output, Console.In, new Tailscale()).RunAsync(),
            "agent" => AgentCommand.RunAsync(value, args.AsMemory(Math.Min(args.Length, UsageError)), output),
            "bundle" => BundleCommand.RunAsync(args[1..], output),
            "limit" => LimitAsync(value, detail, output),
            "install" => ServiceManager.InstallAsync(value, detail, output),
            "uninstall" => ServiceManager.UninstallAsync(output),
            "network" => new NetworkCommand(new Tailscale(), output).RunAsync(),
            "cloud" => CloudCommand.Create(AgentGridPaths.Node, output).RunAsync(args.AsMemory(1)),
            "firewall" => FirewallCommand.RunAsync(args.AsMemory(1), output),
            "startup" => ShowStartupAsync(output),
            "rights" => ServiceManager.SetRightsAsync(value, detail, output),
            "headless" => ServiceManager.SetHeadlessAsync(value, detail, output),
            "awake" => SetAwakeAsync(value, output),
            "updates" => UpdateCommand.ChooseAsync(value, output),
            "update" => UpdateCommand.InstallAsync(output),
            "status" => StatusCommand.RunAsync(output),
            "pair" => PairAsync(value, output),
            "masters" => DeviceCommand.ListAsync(AgentGridPaths.Node, output),
            "revoke" => DeviceCommand.RevokeAsync(AgentGridPaths.Node, args[1..], output),
            "listen" => ListenAsync(value, detail, output),
            "allow" => AllowAsync(value, output),
            _ => RunInternalAsync(command, value, output),
        };
    }

    /// <summary>Runs a command that AgentGrid itself uses, or shows the help text.</summary>
    /// <param name="command">The command.</param>
    /// <param name="value">Its option.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    private static Task<int> RunInternalAsync(string command, string value, TextWriter output) => command switch
    {
        Rehearsal.Command => Rehearsal.ServeAsync(value),
        "verify" => UpdateCommand.VerifyAsync(value, output),
        "switch" when OperatingSystem.IsWindows() => UpdateCommand.SwitchAsync(value, output),
        "remove" when OperatingSystem.IsWindows() => WindowsServiceInstaller.CleanUpAsync(),
        _ => ShowHelpAsync(command, output),
    };

    /// <summary>Shows the help text.</summary>
    /// <param name="command">The command that was asked for.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero when help was asked for.</returns>
    private static async Task<int> ShowHelpAsync(string command, TextWriter output)
    {
        await output.WriteLineAsync(Help).ConfigureAwait(false);
        return command is "help" or "--help" or "-h" ? 0 : UsageError;
    }

    /// <summary>Shows whether the node starts together with this computer.</summary>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero when it does.</returns>
    private static async Task<int> ShowStartupAsync(TextWriter output)
    {
        var isInstalled = await ServiceManager.IsInstalledAsync().ConfigureAwait(false);
        await output.WriteLineAsync(isInstalled ? "The node starts with this computer." : "The node does not start with this computer.").ConfigureAwait(false);
        return isInstalled ? 0 : 1;
    }

    /// <summary>Changes when this computer must not go to sleep.</summary>
    /// <param name="when">The choice.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    private static async Task<int> SetAwakeAsync(string when, TextWriter output)
    {
        if (!Enum.TryParse<AwakeMode>(when, ignoreCase: true, out var mode) || !Enum.IsDefined(mode))
        {
            return await ShowHelpAsync(string.Empty, output).ConfigureAwait(false);
        }

        var store = new NodeStore(AgentGridPaths.Node);
        store.SaveSettings(store.LoadSettings() with { Awake = mode });
        await output.WriteLineAsync(mode switch
        {
            AwakeMode.Working => "This computer stays awake while agents work.",
            AwakeMode.Always => "This computer stays awake as long as the node runs.",
            _ => "The settings of this computer decide when it sleeps.",
        }).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Creates a pairing code.</summary>
    /// <param name="address">The address masters will use, or an empty string for all of this machine's.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    private static async Task<int> PairAsync(string address, TextWriter output)
    {
        var ticket = NodeHost.CreateTicket(AgentGridPaths.Node, address);
        await output.WriteLineAsync("Paste this line into Settings, Computers on the master. It works once, for 10 minutes:").ConfigureAwait(false);
        await output.WriteLineAsync(ticket.ToString()).ConfigureAwait(false);
        await output.WriteLineAsync($"A master in the same network finds this computer by itself and only needs the short code: {ticket.ShortCode}").ConfigureAwait(false);
        var settings = FirewallCommand.LoadSettings();
        if (!settings.IsShared)
        {
            await output.WriteLineAsync("Only this machine can connect. To allow others, run agentgrid-node network, or for the local network agentgrid-node listen 0.0.0.0").ConfigureAwait(false);
            return 0;
        }

        var problem = await NodeHost.CheckAsync(AgentGridPaths.Node).ConfigureAwait(false);
        if (problem.Length > 0)
        {
            await output.WriteLineAsync(problem).ConfigureAwait(false);
        }

        await FirewallCommand.ShowAsync(settings, output).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Changes where the node listens.</summary>
    /// <param name="address">The address.</param>
    /// <param name="port">The port, or an empty string to keep it.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    /// <exception cref="InvalidOperationException">This computer does not have the address.</exception>
    private static async Task<int> ListenAsync(string address, string port, TextWriter output)
    {
        var store = new NodeStore(AgentGridPaths.Node);
        var settings = store.LoadSettings();
        var number = settings.Port;
        var isAddress = IPAddress.TryParse(address, out var parsed) && parsed.AddressFamily == AddressFamily.InterNetwork;
        if (!isAddress || (port.Length > 0 && !int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out number)))
        {
            return await ShowHelpAsync(string.Empty, output).ConfigureAwait(false);
        }

        if (!parsed!.Equals(IPAddress.Any) && !IPAddress.IsLoopback(parsed) && Array.IndexOf(HostAddresses.Find(NodeSettings.AnyAddress, isPrivate: false), address) < 0)
        {
            throw new InvalidOperationException($"This computer does not have the address {address}. Use 0.0.0.0 for all of its addresses.");
        }

        var changed = settings with { Address = address, Port = number };
        store.SaveSettings(changed);
        await output.WriteLineAsync(number == settings.Port
            ? $"The node listens on {address}:{number}."
            : $"The node will listen on {address}:{number} after it restarts. Pair the other computers again then.").ConfigureAwait(false);
        if (changed.IsShared)
        {
            await FirewallCommand.ShowAsync(changed, output).ConfigureAwait(false);
        }

        return 0;
    }

    /// <summary>Changes one of the limits.</summary>
    /// <param name="name">The limit.</param>
    /// <param name="text">The new value.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    private static async Task<int> LimitAsync(string name, string text, TextWriter output)
    {
        var store = new NodeStore(AgentGridPaths.Node);
        var settings = store.LoadSettings();
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || SettingsEditor.SetLimit(settings, name, value) is not { } changed)
        {
            return await ShowHelpAsync(string.Empty, output).ConfigureAwait(false);
        }

        store.SaveSettings(changed);
        await output.WriteLineAsync($"The limit for {name} is {value}.").ConfigureAwait(false);
        return 0;
    }

    /// <summary>Changes the most access a master may ask for.</summary>
    /// <param name="level">The level.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    private static async Task<int> AllowAsync(string level, TextWriter output)
    {
        if (!Enum.TryParse<PermissionLevel>(level, ignoreCase: true, out var permission) || !Enum.IsDefined(permission))
        {
            return await ShowHelpAsync(string.Empty, output).ConfigureAwait(false);
        }

        var store = new NodeStore(AgentGridPaths.Node);
        var settings = store.LoadSettings();
        store.SaveSettings(settings with { Limits = settings.Limits with { MaxPermission = permission } });
        await output.WriteLineAsync($"Masters may ask for at most {permission} access.").ConfigureAwait(false);
        return 0;
    }
}
