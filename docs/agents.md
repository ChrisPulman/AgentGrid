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
