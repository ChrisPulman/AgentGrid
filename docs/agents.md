# Agents

AgentGrid finds these agents by itself when they are installed for the user that runs the node. Each one keeps its own settings and sign-in.

| Agent | Product name | Program | Sign in with |
| --- | --- | --- | --- |
| Claude Code | `claude` | `claude` | `claude`, then `/login` |
| OpenAI Codex | `codex` | `codex` | `codex login` |
| GitHub Copilot | `copilot` | `copilot` | `copilot login` |
| Grok Build | `grok` | `grok` | `grok login` |
| OpenCode | `opencode` | `opencode` | `opencode auth login` |
| Google Antigravity | `antigravity` | `agy` | `agy acp --login` |
| Muse Code | `muse` | `muse` | `muse`, then `/login` |
| Pi | `pi` | `pi` | `pi auth login <provider>` |
| fx | `fx` | `fx` (Linux and macOS only) | `fx login` |
| Kiro | `kiro` | `kiro-cli` | `kiro-cli login` |

Claude Code, Codex and Pi have a driver of their own. The others speak the [Agent Client Protocol](https://agentclientprotocol.com) (ACP).

## Install an agent

**Install agents…** in **Settings** lists the agents from this table that a computer does not have. On the command line:

```text
agentgrid-node agent install
agentgrid-node agent install codex
```

AgentGrid runs the installer that the maker publishes. On Windows, Claude Code, Codex and GitHub Copilot come from WinGet, and the others from their maker's script. OpenCode, fx and Kiro have no installer for Windows. Installing means that you accept the maker's terms. An agent that is already there is not changed, and you sign in yourself. [Update agents](https://github.com/ChrisPulman/AgentGrid/wiki/Agents#update-agents) explains how to get newer versions.

## Add an agent

A second account of a product needs a name and a settings folder of its own:

```text
agentgrid-node agent add copilot Work home=/home/me/.copilot-work
```

Sign in once with that folder. AgentGrid sets the variable the product uses for it, such as `COPILOT_HOME`.

### Lightweight account profiles

Run multiple Codex or Claude accounts on one node. Each has a separate settings directory and usage state. They share the installed provider, operating system user, file permissions, desktop and internet access. AgentGrid starts no additional VM or node service for these accounts. Active agents and their tools still consume resources.

1. Open **Settings → This computer → Agents** on the host that runs the provider.
2. Under **Add an agent**, choose Codex or Claude, tick **Create a separate local account profile**, give it a distinct name and select **+**. Leave **Program** blank to reuse the detected installation.
3. Copy the sign-in command and run it in a terminal on that host as the node owner. The provider handles authentication and reports its status. Verify the account before ticking the new profile to enable it. Use the key beside the profile to recover the command later.
4. In **Settings → Orchestrators**, add the primary and backup profiles in the order they should lead. For a delegated task, enable the accounts as workers and include both in the task’s selection. Configure backups before starting the task. A one-off explicit account choice still pins that submission to one account.

When an account reports a usage limit, AgentGrid looks for another eligible selected node. To continue on this host, give the backup the same project folder and equal or lower access. The replacement starts a fresh provider session with the task and screened public progress. It does not inherit the first account’s private session. AgentGrid collects partial worker edits through the usual project checks. Inspect conflicts before continuing. A refusal to use a credential stops the attempt. AgentGrid does not route around that decision.

Use **Settings → Computers** to limit simultaneous agents and set the CPU threshold, free memory target and per-agent memory estimate. These are scheduling inputs. For example, configure four accounts with two simultaneous agents if the computer also runs your development tools.

On a headless node, run the same setup from a terminal. Repeat with another name for each account.

~~~text
agentgrid-node agent profile codex Codex-A
agentgrid-node agent login Codex-A
agentgrid-node agent status Codex-A
agentgrid-node agent enable Codex-A
agentgrid-node agent profile claude Claude-A
agentgrid-node agent login Claude-A
agentgrid-node agent enable Claude-A
~~~

Use the same AgentGrid home for registration, login and operation. Removing a profile unregisters it and leaves its sign-in files on the computer. Sign out using the provider in that settings directory before removing the profile if you want to revoke access. Provider or organization credential policies may still choose a shared sign-in. Always confirm the identity in the provider before enabling a profile.

### Use an existing settings folder

In **Settings → This computer → Agents**, select the product and give the account a distinct name. Browse to a separate settings folder for each account. Leave the program field empty to use the detected executable. Check the profile path under each configured agent before assigning work.

Sign in from a fresh terminal for each profile. For example, on Windows, create or select the folder first, then run the matching PowerShell commands.

```powershell
$env:CODEX_HOME = 'C:\AgentProfiles\Codex-Work'
codex login
codex login status
```

```powershell
$env:CLAUDE_CONFIG_DIR = 'C:\AgentProfiles\Claude-Work'
claude auth login
claude auth status
```

Check the account reported by the provider. Credentials from the OS credential store or inherited environment may take precedence. These settings folders share the Windows user’s file permissions, network and desktop. Use separate operating system accounts or virtual machines and independent clones when a task needs a security boundary.

### Recover a local node

If the local node fails to start, the Master explains the problem in Settings. When two profiles use the same port, quit the affected instance. In a terminal with `AGENTGRID_HOME` pointing at that profile, use `agentgrid-node listen 127.0.0.1 47822` with a free port, then restart that instance. Loopback accepts local connections only. Remote pairings may need to be renewed if you change an existing listener.

### Custom agents

Any other program that speaks ACP can be added with the arguments that start it:

```text
agentgrid-node agent add other Mine path=/opt/mine/mine args="acp"
```

The public ACP registry lists more agents. Search it with **More agents…** in **Settings**, **This computer**, or on the command line:

```text
agentgrid-node agent registry qwen
agentgrid-node agent add qwen-code Qwen
```

The registry is only loaded when you ask for it. An agent that comes as a package is downloaded and started with `npx` or `uvx`, so add only agents you trust. An agent that is a program has to be installed first.

## Access

| Access | Agents that speak ACP |
| --- | --- |
| `ReadOnly` | They use their planning mode when they have one, and every request to change something is refused. |
| `Supervised` | You are asked before each change and command. |
| `AutoEdit` | Changes and commands are allowed. Only the questions of the agent itself reach you. |
| `Full` | Everything is allowed. |

An agent that changes the project without asking, although it has to ask, is stopped.

## Models, efforts and accounts

AgentGrid never has a list of its own. It asks the installed agent, without sending a prompt:

| Agent | Models and efforts | Usage that is left |
| --- | --- | --- |
| Claude Code | From its control channel, with the default effort and whether a model has Ultracode | During a task |
| Codex | From its app server | From its app server |
| GitHub Copilot | From its server mode, or over ACP with an older version | From its server mode |
| Pi | From its RPC mode | During a task |
| The others | Over ACP, when they offer a choice | During a task, from their error messages |

- A model that asks for your consent first is left out until you gave it in the agent itself.
- When you use your own provider for Copilot (`COPILOT_PROVIDER_BASE_URL`), its credits do not count.
- `ultra` of Codex works with helpers. `persistent` goes on for hours and can do work you did not ask for.

## Limits

- Pi has no way to ask, so it runs only with `ReadOnly` or `Full`.
- fx has no program for Windows.
- MCP servers are listed for Claude Code, Codex, Copilot and Kiro. The other agents use their servers, but do not say which ones they have.
- Antigravity can open a browser to sign in.

## Connect hosts

[Connect another computer](https://github.com/ChrisPulman/AgentGrid/wiki/Connecting-computers) explains the steps. With Tailscale no port has to be opened.

### Unattended Windows nodes

On a dedicated Windows host, **Settings → This computer → Start-up** has two independent options for an installed node service. **Keep the node in the Windows service session** keeps work off the desktop even after the owner signs in. **Let agents work as administrator** allows agents and the programs they launch to make system-wide changes when the owner is an administrator. Leave that option off unless the workload requires it.

For a computer with only the Node installed, run these commands **on that host** as the intended service owner. Wait for active tasks to finish first. Installing or changing the service can restart the Node and stop its work. Windows may ask for administrator approval.

```powershell
agentgrid-node startup
# Only if the service is not installed
agentgrid-node install
agentgrid-node headless on
agentgrid-node headless
agentgrid-node rights
```

Use `agentgrid-node headless off` to restore automatic use of the owner's desktop session. The separate commands `agentgrid-node rights administrator` and `agentgrid-node rights user` change privileges. The service uses its configured owner for tasks. Verify provider authentication, repository access and a small test run before relying on unattended work. Interactive sign-in, desktop automation and tests needing a visible window can fail in headless mode. If the service cannot start the owner session, it waits and retries.

**Windows Firewall still applies.** Check the executable named in any alert. An AgentGrid rule covers the Node, and a test executable has its own network policy. For local tests, bind servers to loopback. To check a free port, bind and release a socket without listening. If another machine must connect, ask the host administrator to review the application, port, network profile and source addresses. See [Windows Firewall rules](https://learn.microsoft.com/en-us/windows/security/operating-system-security/network-security/windows-firewall/rules).

### Firewall

In a local network without Tailscale, a host needs TCP port 47821 open in its firewall. This says whether it is, and what to do when it is not:

```text
agentgrid-node firewall
```

**Settings → This computer** shows the same once **Other computers may connect** is on.

**Windows** asks for the rights of an administrator before anything changes.

```text
agentgrid-node firewall open
agentgrid-node firewall open public
agentgrid-node firewall close
```

- `open` lets computers in private networks and in the domain of a company connect. `agentgrid-node install` does the same when other computers may connect.
- `open public` is for a network that Windows treats as public, as it does with most new Wi-Fi networks. Only computers in the same network get through. It is better to tell Windows that the network at home is private: **Settings → Network & internet**, your network, **Private network**.
- `close` removes the rules of AgentGrid. Removing AgentGrid does that as well.

**Linux** needs a command. AgentGrid shows it, and only `agentgrid-node setup` runs it, when you agree. With ufw or firewalld it looks like this, with the addresses of your own network:

```text
sudo ufw allow from 192.168.1.0/24 to any port 47821 proto tcp
```

```text
sudo firewall-cmd --permanent --add-rich-rule='rule family="ipv4" source address="192.168.1.0/24" port port="47821" protocol="tcp" accept'
sudo firewall-cmd --reload
```

**macOS** asks once whether AgentGrid may accept connections. Choose **Allow**. You can change it later under **System Settings → Network → Firewall → Options**.
