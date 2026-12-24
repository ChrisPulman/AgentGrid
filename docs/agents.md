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
| Muse Code | `muse` | `muse` | `muse login` |
| Pi | `pi` | `pi` | `pi auth login <provider>` |
| fx | `fx` | `fx` (Linux and macOS only) | `fx login` |
| Kiro | `kiro` | `kiro-cli` | `kiro-cli login` |

Claude Code, Codex and Pi have a driver of their own. The others speak the [Agent Client Protocol](https://agentclientprotocol.com) (ACP).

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
| `AutoEdit` | Changes in the project are allowed. You are asked about everything else. |
| `Full` | Everything is allowed. |

An agent that changes the project without asking, although it has to ask, is stopped.

## Limits

- Pi has no way to ask, so it runs only with `ReadOnly` or `Full`.
- fx has no program for Windows.
- MCP servers are listed for Claude Code, Codex, Copilot and Kiro. The other agents use their servers, but do not say which ones they have.
- Antigravity can open a browser to sign in.

## Connect hosts

A host that accepts other computers needs TCP port 47821 open in its firewall. On Linux with firewalld:

```text
sudo firewall-cmd --permanent --add-port=47821/tcp
sudo firewall-cmd --reload
```
