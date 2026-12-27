
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="branding/hero-dark.png">
  <source media="(prefers-color-scheme: light)" srcset="branding/hero-light.png">
  <img src="branding/hero-light.png" alt="AgentGrid — One grid. Every agent. A prismatic orchestration core connects six illuminated agent nodes." width="100%">
</picture>

[![ci](https://github.com/ChrisPulman/AgentGrid/actions/workflows/ci.yml/badge.svg)](https://github.com/ChrisPulman/AgentGrid/actions/workflows/ci.yml)

AgentGrid runs coding agents such as Claude Code, OpenAI Codex and GitHub Copilot as one team, on this computer and on others.
You give a task to an orchestrator. It plans the work, hands parts of it to the other nodes, and gives you the result.

Everything is C# on .NET 11, with an Avalonia desktop application and a node that can run without a screen. Both publish ahead of time as native programs for Windows, Linux and macOS.

[Get started](#get-started) · [Connect another computer](#connect-another-computer) · [Desktop guide](#desktop-guide) · [Settings](#settings) · [Projects](#projects) · [Node commands](#node-command-reference) · [Background services](#background-services) · [Updates](#updates) · [Troubleshooting](#troubleshooting) · [Build](#build)

![A task in AgentGrid. The orchestrator has shared the work between two computers, and one agent asks before it runs a command.](docs/images/task.png)

*The pictures in this guide show the real programs with two sample computers.*

## Words

| Word | Meaning |
| --- | --- |
| Master | The desktop program you type tasks into. |
| Host | A computer that runs `agentgrid-node`. |
| Node | One agent on a host, such as Claude Code or Codex. A host can have any number of them. |
| Orchestrator | The node that leads a task. You choose it, and you can choose others that take over if it is lost. |

## Get started

### What each computer needs

- At least one of the [supported agents](docs/agents.md) on each host that will do work, such as Claude Code, OpenAI Codex or GitHub Copilot. AgentGrid finds the ones that are installed and can [install missing ones](#install-missing-agents). Sign in to each agent in a terminal under the same user account that will run AgentGrid.
- AgentGrid looks on the search path and in the usual folders. You can also register an explicit executable path with `agent add`.
- Install Git 2.40 or newer for repository work. For GitHub pull requests, install the [GitHub command line](https://cli.github.com) and run `gh auth login` on the host holding the project.
- Put the native AgentGrid programs in a stable folder. CI uploads `agentgrid-win-x64`, `agentgrid-linux-x64` and `agentgrid-osx-arm64` artifacts from successful runs of the [CI workflow](https://github.com/ChrisPulman/AgentGrid/actions/workflows/ci.yml). You can also [build from source](#build). Native published programs do not require the .NET SDK to run.

Commands below assume `agentgrid-node` is on your `PATH`. Otherwise use its full path, `./agentgrid-node` on Linux/macOS, or `.\agentgrid-node.exe` in PowerShell. The desktop executable is `AgentGrid` (`AgentGrid.exe` on Windows).

### Use this computer only

1. Start **AgentGrid**. It connects to this user's running local node, or starts an embedded node when none is running.
2. Open **Settings → This computer** to choose local agents and owner limits. You can instead run `agentgrid-node setup` before starting the app; pressing Enter in the wizard keeps the displayed answer.
3. Open **Settings → Orchestrators**, add a ready node and put your preferred leader first.
4. Choose **Open** to select a project folder, or leave the project unset to use the node's default working folder.
5. Type a task and choose **Send** or press **Ctrl+Enter**.

An embedded node stops when you close the desktop app. Install a [background service](#background-services) if it should keep running independently.

## Connect another computer

The two computers can be in the same network or anywhere on the internet. No server stands between them: the master connects straight to the host, and both check each other's certificate.

### With the desktop program

Install AgentGrid on both computers. Start with the one that **helps**, because it creates the pairing code. On both, open **Settings → Computers → Connect two computers…**.

1. Say what this computer is for.

   ![Step 1: this computer helps, or I work here.](docs/images/connect-1.png)

2. Say where the computers are. **Anywhere** uses [Tailscale](https://tailscale.com), a private encrypted network between your own computers. It is free for personal use and needs no open port. **In the same local network** connects them directly.

   ![Step 2: anywhere with Tailscale, or in the same local network.](docs/images/connect-2.png)

3. For **Anywhere**, set up Tailscale. On Windows, **Set up Tailscale** installs it, opens the sign-in page and waits for you. On a Mac, AgentGrid names the page to download it from. On Linux, run `agentgrid-node network` in a terminal, which asks for your password. Use the same account on both computers. A Tailscale that is already there keeps its account and its settings.

   ![Step 3: Tailscale is connected.](docs/images/connect-3.png)

4. The computer that helps shows a pairing code. **In the same local network**, the computer you work at finds the other one by itself: choose it there and type its short code, such as `K7QP-4M2X`. For **Anywhere**, paste the long code into the same step and choose **Add**. A code works once, for ten minutes. Turn on **Run the node on start-up**, so that the computer helps without AgentGrid being open. When its firewall is in the way, the same step says so. On Windows it offers **Open the firewall…**, elsewhere it shows what to do.

   ![Step 4: the pairing code.](docs/images/connect-4.png)

Afterwards the **Grid** tab shows the computer and its agents. Add remote leaders under **Settings → Orchestrators**. For repository tasks, use **Project → Clone to …**, so that every host that might lead has its own folder of the project.

Tailscale asks each computer to sign in again after 180 days. For a host, turn that off: open the **Machines** page of Tailscale, choose the computer's menu and **Disable key expiry**.

### Find computers in the local network

**Settings → Computers → Look for computers** lists every computer in your network that runs AgentGrid and lets others connect. Choose **Add…** and type the short code that the other computer shows under **Settings → This computer → Create pairing code**, or with `agentgrid-node pair`.

![Settings, Computers: a computer in the network is added with its short code.](docs/images/nearby.png)

AgentGrid asks the computers on TCP port 47821, the port that masters use anyway, so nothing else has to be opened. A computer only tells its name and its operating system. Both sides prove that they know the short code, so no other computer can pose as the one you chose. In a network with more than 1,024 addresses, only the 254 closest to your own are asked. Computers with AgentGrid 0.4 or older are listed by their address and need the long code.

### Change a computer to Tailscale

A computer that was added in the local network can move to Tailscale later, for example before you travel:

1. While both are connected, open **Settings → Computers** and choose **Connection…** on the other computer.
2. Choose **Switch to Tailscale**. AgentGrid installs Tailscale on both computers where it is missing, opens the sign-in page for each and then switches. Use the same account twice. An installation can ask for permission on the screen of the other computer.

![Connection… shows how the computer is reached and what Tailscale needs on both.](docs/images/switch.png)

AgentGrid first checks that the other computer answers over Tailscale with its own certificate, and keeps the old way when it does not. **Use the local network first** goes back. The same place takes another address or name for a computer that is offline. A Mac or Linux computer without Tailscale shows what to do there instead.

### Use the cloud of an agent

Some makers run their agents on Linux computers in their cloud. There are two ways to use them. Both count towards your usage there.

| Maker | A node in the cloud | Tasks for the cloud |
| --- | --- | --- |
| Claude Code on the web | Yes, see below. You start the session yourself, because its command line does not let a program start one. | |
| Codex Cloud | Only while a task runs there, so tasks are the better way. | `agent add codex "Codex cloud" cloud=<environment>` |
| GitHub Copilot | No. Its firewall and its short tasks do not suit a node. | `agent add copilot "Copilot cloud" cloud=github` |

#### Run a node in the cloud

You cannot sign in to such a computer, but its agent can work there for you:

1. Give the environment **full network access** in the settings of its maker. The node and Tailscale are loaded from the internet.
2. Open **Settings → Computers → Use a cloud environment…** on your computer. Connect this computer with Tailscale there when it is not yet.
3. Choose **Copy the task**, and give the text to the agent in a new cloud session.
4. The agent shows a sign-in page of Tailscale. Open it, sign in with the same account, and tell the agent that you have.
5. The agent shows a line that starts with `agentgrid://`. Paste it under **I have a pairing code**.

![The steps for a cloud environment.](docs/images/cloud.png)

The maker pauses the environment when nothing happens there. The agent keeps it awake while it has work, and for 20 minutes after that. What happens then:

| Situation | What to do |
| --- | --- |
| The environment is paused | The computer is shown as *Asleep*, and its work goes to other nodes. **Wake up** sends a message to the session, which starts the node again. It needs Claude Code on your computer, signed in to the same account. The files and the pairing are still there. |
| The environment was replaced | The first command also sets everything up again, but Tailscale asks for a new sign-in, and you need the new pairing code. The computer keeps its place and its settings in AgentGrid. Remove the old entry on the **Machines** page of Tailscale. |
| The session is gone | Open a new one, and give it the text of **Copy the setup task**. |

For a quicker start, a setup script of the environment can load the program in advance:

```bash
mkdir -p ~/.agentgrid && cd ~/.agentgrid
curl -fsSL https://github.com/ChrisPulman/AgentGrid/releases/download/v<version>/agentgrid-<version>-linux-x64.tar.gz | tar xz --strip-components=1
```

It cannot start the node, because programs do not survive the script. A key of Tailscale in the variable `TS_AUTHKEY` saves the sign-in, but everybody who uses the environment can read it, so use one that expires soon. The setup needs the version of AgentGrid that you use, or a later one, to be released.

A node in the cloud is a helper. It answers your computer through Tailscale but cannot reach your other computers, so do not let it lead.

#### Give tasks to Codex Cloud or to Copilot

Add the agent on any of your computers, under **Settings → This computer → Add an agent** or on the command line. Codex needs the identifier of an environment that you made at Codex, and a Codex that is signed in. Copilot needs the [GitHub command line](https://cli.github.com) 2.80 or newer, signed in with `gh auth login`, and a plan with its cloud agent. The agent then works like any other node, with these differences:

- It only sees what is on GitHub. When the project has changes that are not there, the task fails and says so. AgentGrid never pushes your work by itself.
- Its result comes back through a branch, for Copilot with a pull request, and AgentGrid merges it into your project. The branch stays on GitHub.
- It cannot ask questions, so it needs the access **AutoEdit** or **Full**. Codex can also only read.
- It does not get files that you attach to a prompt.
- **Stop** ends the wait here. A task of Copilot goes on at GitHub until you stop it there.

### Without a desktop

On a server, answer the questions of the setup. It covers the same steps and every setting of the node. An empty answer keeps the value in brackets.

```text
agentgrid-node setup
```

![The questions of agentgrid-node setup.](docs/images/setup.png)

Say **yes** to the last two questions to start the node with the computer and to get a pairing code. You can do each step on its own as well:

```text
agentgrid-node network
agentgrid-node install
agentgrid-node pair
```

### In a local network without Tailscale

```text
agentgrid-node listen 0.0.0.0
agentgrid-node install
agentgrid-node pair
```

The firewall of the host must let TCP port **47821** in. `agentgrid-node firewall` tells you whether it does. On Windows, `agentgrid-node install` and `agentgrid-node firewall open` add the rule, and Windows asks you before that. See [Firewall](docs/agents.md#firewall) for networks that Windows treats as public, for Linux and for macOS.

A code contains the name and all addresses of the host, and AgentGrid tries them side by side. It keeps the one from the code for good and starts with the one that worked last. When the router gives the host another address, a master that is connected learns it, and one that is not finds the host again, see [After a lost connection](#after-a-lost-connection-a-restart-or-a-power-cut). If the computers only reach each other in another way, put that name or address into the code, for example `agentgrid-node pair 192.168.1.20`.

### When a computer is busy or an agent has no usage left

![This computer is very busy, one agent waits for its reset, and another one needs a top-up.](docs/images/busy.png)

**Grid** shows the CPU load and the used memory of every computer. **Very busy** appears when one of them reaches 90 %, or memory runs out.

- **This computer stays in the grid.** Your own work starts here however busy it is, because the load may come from your own agents. Only **Agents at a time** limits it. When another computer has room, the work goes there first.
- **Other computers** start no new agents while they are over their limits. The work waits or goes to another node.

An empty battery in front of an agent means that its account has no usage left. The agent gets no work until then:

| Symbol | Meaning |
| --- | --- |
| Orange | A usage limit is reached. AgentGrid uses the agent again after the reset. When the provider does not say when that is, AgentGrid tries again after 15 minutes. |
| Red | The credits are used up, or a spend limit is reached. Top up the account with its provider. AgentGrid tries again once a day. |

The ring beside an agent shows how much of its limit is used. A full ring means that nothing is left. It turns orange at 75 % and red at 90 %. Point at it to see every limit, what is left of it and when it starts again. With several limits, the ring shows the one that is used most, without those for a single model.

An empty gray ring means that the usage is not known. Claude Code with a subscription, Codex and GitHub Copilot report it. The other agents do not, and neither does a computer with an older AgentGrid.

AgentGrid asks these three about their accounts when it starts and every ten minutes, without sending a prompt, so the ring can lag behind a running task. Only Codex and GitHub Copilot also say this way whether the account can still work. The others say it only during a task, so they look ready until a task was refused. A plan that allows usage beyond its credits does not count as used up.

After a top-up, select the agent and choose **Use again**. AgentGrid then uses it at once, even when its provider needs some minutes to notice the top-up.

### Install missing agents

**Settings → Computers → Install agents…** lists the agents that a host does not have, and installs one with the installer of its maker. On the host itself use **Settings → This computer**, or:

```text
agentgrid-node agent install
agentgrid-node agent install claude
```

- The list shows how long each installation has been running, then **Installed** or what went wrong. Agents are installed one after the other, and you can go on working.
- An agent that is already there is not changed. For a newer version, see [Update agents](#update-agents).
- Then sign in once on that computer. AgentGrid shows the command for it. It never sees your password.
- A host accepts this only from a paired master, only for the agents on its own list, and only while its owner allows it.

### Update agents

An arrow next to a node means that its agent is out of date. Open **Settings → Nodes**, select it and choose **Update**. AgentGrid updates the agent on its own computer in the way it was installed there:

| Installed with | Updated with |
| --- | --- |
| WinGet | `winget upgrade` |
| Homebrew | `brew upgrade` |
| npm | `npm install -g` |
| The maker's own installer | The agent's own command, such as `codex update` or `opencode upgrade` |

- The agent gets no new work during the update. One that is at work is not updated; try it again when its tasks have ended.
- Its settings and sign-in stay as they are.
- When an agent was installed for all users of a Linux or macOS computer, for example with `apt` or `dnf`, AgentGrid only shows that it is out of date. Update it there in the same way.
- AgentGrid never updates an agent by itself. Some agents do that on their own. Muse Code always does, so AgentGrid shows no newer version for it.
- A host accepts this only from a paired master, and only while **Masters may install and update agents** is on there.

On the host itself, the first command lists the newer versions and the second one installs one:

```text
agentgrid-node agent update
agentgrid-node agent update codex
```

## Desktop guide

- **New task** starts a separate conversation in the selected project.
- Point at a task and press the right mouse button to **Rename** or **Delete** it, or press F2 or Delete. The name stays with the conversation. A task that still works cannot be deleted, nor one that a scheduled task on the list has started. Files that a task has changed stay.
- The pin at the top of the left panel folds it into a narrow bar. There, each task is a symbol for its state: a play sign while it works, a check mark when it is done, an exclamation mark when it needs you, a cross when it failed and a square when it was stopped. Point at it to see its name. The first button opens the whole panel over the task, and the pin keeps it open again.

  ![The folded panel: the finished task is a check mark. The prompt marks a word that is not spelled right.](docs/images/panel.png)

- **Tasks** on the left are grouped by their project, in the order of the project list. Tasks without a project come first, under **No project**. A prompt for another project than the one of the task on the screen, or for **No project**, starts a task of its own. New tasks come first. Click a task to read its transcript and send a follow-up after it finishes. Its project opens as well, also when you had closed it. Click the name of a project to fold its tasks. A folded project still shows when one of its tasks runs or needs you.
- **Send** starts work with the selected project and orchestrator order. A prompt must contain text, even when attachments are present.
- **Goal** next to the prompt lets the grid work until the goal is reached, see [Goals](#goals).
- **Scheduled tasks** starts tasks at set times, see [Scheduled tasks](#scheduled-tasks).
- **Stop** requests cancellation of the selected active task. Review the project afterward for changes already made.
- The task view shows a card for the leader and for each part of the work. Cards that need you or work come first, finished ones last. Point at a card to see its host, model, full state and request.
- What an agent says is always shown. Its commands are folded into one line such as **12 steps**, which a click opens.
- Questions of the agents are stacked, so you see one at a time. AgentGrid sends your answers together after the last one. Permission requests appear there as well, with **Allow** and **Deny**.
- The orchestrator asks in the same way: each card shows its options with the recommended one first, and a box for your own answer. Questions and proposals that it writes as text, such as "Questions for you" or "unless you object", become cards too.
- Answers are formatted: headings, lists, tables, quotations, code and links. Click a link to open it in your browser.
- **Steer** changes the task that runs. The orchestrator stops what it is doing, reads your message and goes on in the same conversation. Nodes keep working on their sub-tasks unless the orchestrator ends them. A message to a task that waits for you counts as your answer to the questions that are left. Use Ctrl+Enter.
- **Queue** adds the next task, also with files, skills or as a goal. Tasks in the queue start one after the other in the same conversation, also while AgentGrid is closed. You can change their order, edit or remove them, or steer the running task with one. When a task fails or you stop it, the queue waits until you choose **Start next**. Use Ctrl+Shift+Enter.
- **Grid** shows computers and nodes. **Manage** opens their settings. **Project** shows the selected project's files, branches and pull requests.
- **Settings** opens with **Ctrl+,**. **Done** returns to the workspace. The three small buttons at the bottom choose the theme of the system, the light one or the dark one.

![The finished task in the dark theme.](docs/images/result.png)

## Settings

### General

The theme, the version, the folder with AgentGrid's files, and links to the project, its author and this documentation. **Look for new versions of AgentGrid** checks GitHub after the start and every six hours, and **Check now** does it at once. **Keep the other computers up to date** brings this version to every computer with an older one, see [Updates](#updates).

### Orchestrators

![Settings, Orchestrators: the order of the leaders.](docs/images/orchestrators.png)

The first node leads every task. When its computer is lost or its subscription is used up, the next one takes over. Another leader on the same computer takes over only when the first one has no usage left. A leader that is not ready for another reason, for example because it is signed out, does not hand over to its neighbour; the prompt says what is wrong. A conversation stays with the leader that took it over. **Add** makes a node a leader, the arrow moves it up, and **Remove** takes it off the list. Choose leaders on different computers, so that a task survives the loss of one.

The computer of the first leader also starts [scheduled tasks](#scheduled-tasks) and goes on with unfinished and queued ones while the window of AgentGrid is closed. **Put the computer first that is on most of the time**, and turn on **Run the node on start-up** there. The page names the computer that has this duty. It keeps the duty while it cannot be reached.

### Computers

![Settings, Computers: the limits of each computer and the agents that can be installed.](docs/images/computers.png)

| Setting | Meaning |
| --- | --- |
| **Connect two computers…** | The steps in [Connect another computer](#connect-another-computer). |
| **Look for computers** | [Finds computers in the local network](#find-computers-in-the-local-network) and adds them with a short code. |
| **Use a cloud environment…** | [Runs a node in the cloud of an agent](#run-a-node-in-the-cloud). |
| **Wake up**, **Copy the setup task** | Appear for a computer in the cloud that does not answer. |
| **Connection…** | Shows how the computer is reached, and [changes it to Tailscale](#change-a-computer-to-tailscale) or another address. |
| **I have a pairing code** | Adds a computer whose code you have. |
| **Agents at a time**, **Highest CPU load**, **Memory to keep free**, **Most access** | Your limits for this computer. **Apply limits** sends them. The stricter of your value and the owner's value counts. |
| **Look for agents** | Asks the computer again for its agents, models, skills and MCP servers, for example after you signed in to one, and shows what it found. The computer also notices by itself within ten minutes when an agent was installed, updated or removed. |
| **Install agents…** | Installs an agent that is missing there. |
| **Update**, **Update now**, **Try again** | Appear when the computer has an older version, see [Updates](#updates). **Update now** stops the agents that work there. |
| **This computer** | Marks the computer you are at. It is always in the grid, so it has no **Remove**. |
| **Remove** | Forgets the computer. To withdraw your access there as well, use **Revoke** on that computer. |

### Nodes

![Settings, Nodes: what one agent is used for.](docs/images/node.png)

| Setting | Meaning |
| --- | --- |
| **Orchestrators may give work to this node** | Turn it off for an agent that should only lead, or do nothing. |
| **Model** | What the agent uses for work from this grid. The list comes from the installed version of the agent, so a new model can need a new version. *Agent's default* leaves the choice to the agent, and names the model when the agent tells which one it uses. |
| **Effort** | How long the model thinks. The list shows only what the chosen model has, up to *Max*, or *Ultra* and *Persistent* for some models of Codex. When the agent does not tell its own model, choose a model first to see its efforts. |
| **Ultracode** | Claude Code only, for models that have it. Claude plans the work and runs a whole workflow of agents on that computer. It takes longer and uses much more of the account. |
| **Update** | Appears when a newer version of the agent is available, and installs it on the computer of the node. See [Update agents](#update-agents). |
| **Access** | What the agent may do without asking, see [Access](#access). |
| **Folder without a project** | Where it works when a task has no project. Left empty, it is the folder from the setup of that computer, which is shown in grey. **Choose…** lists the folders of that computer, and **Reset** goes back to its own folder. |
| **Instructions** | Text that is added to every task of this node. |
| **Skills and MCP servers** | A list of what the agent offers, with a search. You set these up in the agent itself. |

These settings apply to work from this grid. They never change the agent's own configuration.

### This computer

![Settings, This computer: the settings of the owner.](docs/images/this-computer.png)

Your own work starts here even when the CPU or memory limit is reached. These settings belong to the owner of the computer. A master can tighten them but never loosen them. **Save** applies them within a second. Only a new name or port needs a restart of AgentGrid or its service.

| Setting | Meaning | On the command line |
| --- | --- | --- |
| **Name** | How the computer appears in the grid. | `setup` |
| **Folder without a project** | Where agents work when a task names no folder. **Choose…** opens the folder dialog. | `setup` |
| **Other computers may connect**, **Port** | Off means that only this computer can use its agents. | `listen <address> [port]` |
| **Open the firewall…** | Appears when the firewall keeps other computers out. | `firewall`, `firewall open` |
| **Only over Tailscale** | Refuses every connection that does not come over Tailscale or from this computer. | `network`, `setup` |
| **Masters may install and update agents** | Lets paired masters use **Install agents…** and **Update** here. | `setup` |
| **Newer versions from masters** | Install when no agent works, ask you first, or never. See [Updates](#updates). | `updates <automatic, ask or never>` |
| **Keep this computer awake** | See [Sleep and shutdown](#sleep-and-shutdown). | `awake <working, always or never>` |
| **Agents at a time** | The most agents that run together. | `limit agents <number>` |
| **Highest CPU load** | Above this load no agent starts for others. | `limit cpu <percent>` |
| **Memory to keep free** | An agent starts for others only when this much memory stays free. | `limit memory <megabytes>` |
| **Most access** | The most that a master may ask for. | `allow <level>` |
| **After it is unreachable for** | When an orchestrator on this computer gives a sub-task to another node because the first one is lost. | `node.json` |
| **After it reports nothing for** | The same for a node that is connected but silent. | `node.json` |
| **After it keeps work waiting for** | The same for a node that is too busy to start. | `node.json` |
| **Next orchestrator takes over after** | How long this computer waits for a lost leader before it leads itself. | `node.json` |
| **Run the node on start-up** | Installs the [background service](#background-services). | `install`, `uninstall`, `startup` |
| **Let agents work as administrator** | Windows only. See [Questions of Windows for administrator rights](#questions-of-windows-for-administrator-rights). | `rights <administrator or user>` |
| **Start AgentGrid in the background when I sign in** | Starts the desktop program next to the clock after the sign-in, without its window. | |
| **Agents** | The box in front of an agent lets the grid use it. | `agent enable`, `agent disable` |
| **Install agents…** | Installs one that is missing. | `agent install` |
| **Add an agent** | A second account, another executable or any program that speaks ACP. | `agent add` |
| **More agents…** | The public registry of agents that speak ACP. | `agent registry` |
| **Create pairing code** | Lets one more master use this computer. | `pair` |
| **Revoke** | Stops a master from using this computer at once. | `masters`, `revoke` |

### Notifications

![Two notifications: a question of an agent, and a computer with little disk space.](docs/images/notices.png)

![A notification with a question and its possible answers.](docs/images/question.png)

A question can be answered right in the notification. **Open AgentGrid to see more** shows the whole task instead. When AgentGrid is closed and a task on this computer has a question, its background service starts AgentGrid next to the clock, so that you still see the question.

AgentGrid tells you when an agent has a question, when a task has failed or is paused, when a computer runs out of disk space, and when a task is done. It stays silent about the task on your screen while you use the window.

| Setting | Meaning |
| --- | --- |
| **Show a notification on the screen** | A small window in the corner of the screen. A click opens the task. On Windows the taskbar button flashes too. A notification that waits for you stays until you close it. |
| **Play a sound**, **Volume** | The volume belongs to this sound only and does not change the one of the computer. **Play** lets you hear it. On Linux this needs `pw-play`, `paplay` or `aplay`. |
| **Also tell me when a task is done** | Turn it off to hear only about what needs you. |

### Access

| Access | Intended behavior |
| --- | --- |
| `ReadOnly` | Read and plan without changing files. |
| `Supervised` | Ask before editing files or running commands. |
| `AutoEdit` | Edit the workspace and run commands. Only the questions of the agent itself reach you. |
| `Full` | Run without asking for approval. |

Choose access deliberately: a host runs agents with its user's filesystem and account access. AgentGrid maps these levels to the agent's supported permission controls.

## How a task runs

1. The orchestrator gets your prompt and a list of the nodes: their model, load, skills, MCP servers and usage limits.
2. It answers with a plan. Each part goes to the node it names, or to the best free one.
3. Nodes report their progress all the time. A part moves to another node when its host is lost for too long, runs short of memory, or its subscription reaches a usage limit. If no other node is free, the orchestrator does the work itself.
4. The orchestrator gets the results and either plans more or answers you.

The other orchestrators keep a copy of the state. When the first one is lost, the next one goes on from there.

### Goals

Turn on **Goal** next to the prompt, and describe what must be true at the end, for example "All tests pass and the README explains the new option". The orchestrator goes on by itself, turn after turn, until it has checked that the goal is reached. It asks you only for what it cannot decide, and goes on after your answer. **Stop** ends it at any time, and it ends by itself after 100 turns.

A goal can use much of your accounts. The limits of the computers and the access of the nodes apply as always.

### Scheduled tasks

![Settings, Scheduled tasks: a new task, and one that runs from Monday to Friday.](docs/images/schedule.png)

Choose **Scheduled tasks** on the left, then **New scheduled task**. A task runs once, every hour, every day, from Monday to Friday or every week, in a project or without one, and also as a goal.

- The computer of your first [orchestrator](#orchestrators) that has the project starts the task, also while AgentGrid is closed. Each task names it. For this, the node must run there: turn on **Run the node on start-up**, or leave AgentGrid in the background.
- When that computer was off at the time, the task starts once as soon as it is on again.
- When you put another computer first while the old one is off, the old one still has the list until it is connected again. A task may then start on both.
- A computer with an AgentGrid older than 0.4.1 starts nothing by itself. Its tasks start while AgentGrid is open here.
- A task that is due waits while no orchestrator is ready.
- A daily task keeps its time of day when the clocks change.
- **Run now** starts it at once, and the switch turns it off without removing it.

### When a disk is full

Each host watches the drives that its agents write to.

| State | Meaning |
| --- | --- |
| **Low disk space** | Less than 10 GB, or less than a tenth of a small drive, is free. You get a notification, and the work goes on. |
| **No disk space** | Less than 2 GB, or less than 2 % of a small drive, is free. The host stops its agents. Their work goes to another host, and another orchestrator takes over when it was the leader. |

When no other host is free, the task is paused and you get a notification. It goes on by itself when there is room again.

## Projects

![The Project tab with a changed file.](docs/images/project.png)

### Open or clone

Choose **Open**, select the host and browse or enter a folder on that host. Choose **Go** to navigate and **Open this folder** to use it. To clone, enter the repository address and choose **Clone**; the folder field is the destination on the selected host. Repository credentials and Git configuration belong to that host's user.

Select a project from the list on the left. In **Project**, the folder selector chooses which host's checkout you inspect and operate on. **Remove…**, there or in the menu of the project's name on the left, takes the project off the list together with its tasks and scheduled tasks. AgentGrid asks you before, and refuses while a task of the project works. The files of the project stay on every computer.

### Work with repositories

The **Project** tab provides:

- A branch selector and **New** menu to create branches or merge another branch into the current one.
- **Fetch**, **Pull** and **Push** when a remote is configured.
- Changed files: select a file to inspect its diff; tick the files to include, enter a commit message, then choose **Commit** or **Commit and push**. **Write message** lets an agent of that computer read the changes of the ticked files and write the message. It can only read. You can change the message before you commit.
- **Discard → Discard changes** to undo the ticked files. The application keeps a recovery copy in the repository.
- **Let the grid solve it** for merge conflicts, **Finish merge** once conflicts are resolved, or **Abort merge**.
- **Pull requests → List** to load requests, **Check out** to work on one, and **Merge** to choose a merge method and merge on GitHub. **New → Open pull request** pushes the current branch and creates a request with your title and description.

For pull request titles and commit messages, use [Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/), for example `feat: add project filtering` or `fix: reconnect a remote host`.

### How project copies work

- For a Git repository, delegated nodes work in isolated copies of the project.
- The orchestrator merges the results into your folder. It never commits them, so you can look at them first.
- Changes that do not fit together are marked in the files. **Let the grid solve it** hands them to the agents.

Ignored files, submodules and Git LFS content are not part of the copies. An orchestrator needs a folder of the project on its own host; use **Clone to …** for other orchestrator hosts.

For a plain folder without Git, agents on that computer share the folder directly and remote computers cannot see it. Choose **Create a repository** to enable repository workflows and isolated distributed copies.

## Prompts

Use **Attach**, paste or drag files and images into the prompt. Pasted text of 8,000 characters or more becomes a text attachment. Remove an attachment with its **×** button before sending. AgentGrid sends attachments to participating hosts and makes local paths available to their agents. Supported image handling depends on the agent; other files are supplied by path.

**Skills and MCP** lists what the agents of the grid have. A skill or server that several nodes have appears once, also when the agents call it differently, and each node uses its own. Work that needs a skill goes to a node that has it. If that node is busy, the work waits for it as long as a sub-task may wait on a node (60 seconds unless you change it). After that another node takes the work, skips the skill and says so.

Open **Skills and MCP**, search and tick the capabilities you want the task to use. Install and configure skills or servers in the agent's own environment, then refresh discovery with **Look for agents**; this picker does not install them.

### Spelling

A wavy red line marks a word that is not spelled right. Press the right mouse button on it for suggestions, or choose **Add to dictionary**. The same menu turns the check off and has **Spelling languages**, where you can choose several. Names of files, addresses, code and short forms are not checked.

AgentGrid uses the spell checker of Windows or macOS with its languages. On Linux it uses Hunspell with the dictionaries that are installed. When they are missing, **Settings → General** shows the command that installs them on your system. Choose **Check again** afterwards; AgentGrid does not have to start again. Your own words stay in AgentGrid.

## Node command reference

Run commands as the owner of the agent installations. Quote names or paths containing spaces.

| Command | Purpose |
| --- | --- |
| `help`, `--help`, `-h` | Show available commands. Running with no arguments also shows help. |
| `setup` | Re-run the interactive wizard; optionally install a service and create a pairing code. |
| `run` | Serve in the foreground until stopped. |
| `install` / `uninstall` | Install and start, or stop and remove, the background service. Settings remain after uninstalling. |
| `startup` | Show whether the node starts with this computer. The exit code is 0 when it does. |
| `rights [administrator\|user]` | Windows only: let agents work as administrator, or with the usual rights of the user. Without a choice, show what they have; the exit code is 0 when they work as administrator. |
| `awake <working\|always\|never>` | Choose when this computer must not sleep. |
| `updates <automatic\|ask\|never>` | Choose whether masters may bring newer versions. |
| `update` | Install the version that waits for you to agree. |
| `network` | Install and connect Tailscale where that is needed, and accept other computers over it. |
| `cloud [id=<identifier>] [name=<name>]` / `cloud wait` | For an agent in the cloud: connect the environment and start the node, or keep it awake while agents work. See [Run a node in the cloud](#run-a-node-in-the-cloud). |
| `status` | Show host load and discovered agents. |
| `agent list` | List detected and manually registered agents and whether each is enabled. |
| `agent install [product]` | Install an agent that is missing with its maker's installer. Without a product, list the missing ones. |
| `agent update [name]` | Install the newest version of an agent in the way it was installed. Without a name, show which agents have a newer one. |
| `agent add <product> <name> [home=<folder>] [path=<file>] [args=<arguments>] [cloud=<environment>] [NAME=value]` | Register a named agent, optionally with its own settings folder, executable, arguments, [environment in the cloud](#give-tasks-to-codex-cloud-or-to-copilot) and environment variables. See [Agents](docs/agents.md) for the products. |
| `agent registry [text]` | Search the public registry of agents that speak the Agent Client Protocol. |
| `agent remove <name>` | Remove a manually added agent. Automatically detected agents can be disabled instead. |
| `agent disable <name>` / `agent enable <name>` | Exclude or restore an agent. |
| `limit agents <number>` | Set the maximum concurrent agents; must be positive. |
| `limit cpu <percent>` | Set the CPU threshold above which new work waits; use 1–100. |
| `limit memory <megabytes>` | Reserve free memory; use zero or a positive number. |
| `listen <address> [port]` | Set the listening IP at once, and an optional port for the next restart. `127.0.0.1` accepts local clients; `0.0.0.0` accepts connections on all IPv4 interfaces. |
| `firewall` | Show whether the firewall of this computer blocks others. |
| `firewall open [public]` / `firewall close` | Open Windows Firewall for the node, or remove the rules of AgentGrid. `public` is for a network that Windows does not trust. See [Firewall](docs/agents.md#firewall). |
| `allow <level>` | Set the host's access ceiling: `ReadOnly`, `Supervised`, `AutoEdit` or `Full`. |
| `pair [address]` | Generate a one-time pairing line, with all addresses of this computer or only the one you name. |
| `masters` | List trusted masters and pairing dates. |
| `revoke <name>` | Remove a master's authorization. |

### Multiple accounts or executable locations

Give each additional account a unique name and settings folder. `home=` becomes the variable that the product uses for it, such as `CLAUDE_CONFIG_DIR` for Claude or `CODEX_HOME` for Codex. Sign in to that agent in a terminal with the same variable set before using it in the grid.

```text
agentgrid-node agent add codex work-codex home=/home/me/.codex-work
agentgrid-node agent add claude work-claude home=/home/me/.claude-work path=/opt/agents/claude
agentgrid-node agent disable work-codex
agentgrid-node agent enable work-codex
agentgrid-node agent remove work-codex
```

Replace the example paths with existing locations on your host. **Settings → This computer → Agents** offers the same add/enable/remove workflow. Refresh discovery after changes. Custom `NAME=value` options are stored in owner settings, so keep that state private.

## Background services

Turn on **Run the node on start-up** in the settings, or run `agentgrid-node install`. Use the published native node for it, and place it in its permanent location before installing on Linux/macOS because those service definitions point to the current executable. While AgentGrid runs the node itself, the service waits, and it takes over when you quit AgentGrid.

### When you close the window

AgentGrid stays next to the clock and goes on working. Choose **Open AgentGrid** in its menu, or start it again, to see the window. **Quit** ends it. On a Linux desktop without such icons, start it again to see the window. **Settings → General → Keep working in the background when I close the window** turns this off.

After **Quit**, the [background service](#background-services) goes on with scheduled, queued and unfinished tasks. Without the service, they wait until AgentGrid runs again.

| System | Installation and lifetime | Restart / inspect |
| --- | --- | --- |
| Windows | Run `agentgrid-node install` as the intended user. Windows asks for the rights of an administrator. Installs **AgentGridNode**, copies the executable to `%ProgramFiles%\AgentGrid`, lets private networks through Windows Firewall when other computers may connect, and runs the node as that user from the start of Windows, also before the user signs in. | Elevated PowerShell: `Restart-Service AgentGridNode`; `Get-Service AgentGridNode`. |
| Linux | Run `agentgrid-node install` as the intended user. Creates `~/.config/systemd/user/agentgrid-node.service` and attempts `loginctl enable-linger` so it survives sign-out. If that fails, installation reports that sign-out will stop it. | `systemctl --user restart agentgrid-node`; `systemctl --user status agentgrid-node`; `journalctl --user -u agentgrid-node`. |
| macOS | Run `agentgrid-node install` as the signed-in user. Creates `~/Library/LaunchAgents/com.chrispulman.agentgrid.node.plist`. Runs while that user is signed in, because agents keep their sign-ins in a store that macOS opens at sign-in. | `launchctl print gui/$(id -u)/com.chrispulman.agentgrid.node`; run `agentgrid-node install` again to reload it. |

Linux/macOS installation captures the terminal's `PATH`; run `install` again after changing agent executable locations. `uninstall` keeps AgentGrid settings and account configuration.

### Questions of Windows for administrator rights

Windows asks before a program gets the rights of an administrator, and the program waits until somebody answers. On a computer without a screen, or while you are away, nobody does. AgentGrid keeps such questions from holding up a task:

- Agents and everything they start run without asking for these rights. A program that needs them fails at once, or works with the usual rights, instead of waiting for an answer.
- Every agent is told that nobody may be there to answer. It looks for a way without these rights, such as an installation for the user only, and otherwise tells you what is left to do.
- A command that asks for the rights itself, such as `Start-Process -Verb RunAs`, still opens the question of Windows. Agents are told not to use it.

When your tasks need these rights, turn on **Let agents work as administrator** under **Settings → This computer**, or run `agentgrid-node rights administrator` on that computer. It needs **Run the node on start-up** and a user who is an administrator. Windows asks once for the change, so do it while you can see the screen of that computer, for example over a remote desktop. The service starts again, and agents that work there stop. From then on Windows does not ask during a task, because the agents have the rights already.

**Every agent, and every program it starts, can then change everything on that computer.** Turn it on only where you accept that, and turn it off again when you no longer need it. No master can change it from another computer.

### After a lost connection, a restart or a power cut

- A master and the hosts look for each other again by themselves, at least every 30 seconds. A host that got another address from the router is found by its other addresses or its name. When that does not help for ten seconds, AgentGrid looks for its certificate in the local network where it was before, and again later, at most 15 minutes apart. No other network is searched.
- Work on a host goes on while the master is away, and the master gets what it missed, even when the host was restarted in between. An orchestrator continues its task after a restart. A sub-task that a restarted host lost goes to a node again.
- What you do while a host is away, such as **Stop**, **Allow** or **Deny**, reaches it later. A commit, merge or file transfer that loses its connection goes on over the next one and is done once. Without a connection for a minute it is reported as failed.
- A connection that is dead without saying so is noticed after 20 seconds.
- On Windows, some Git and agent sign-ins only open once the user has signed in. The node moves into the user's session after the sign-in, as soon as it is idle. A Microsoft Entra account has to sign in before the node starts.
- On a Mac, turn on automatic sign-in if the node must come back without you. macOS offers that only without FileVault.
- Let the computer start when the power returns. On a PC this is a setting of the firmware, often called *Restore on AC power loss*. On a Mac it is **Start up automatically after a power failure**.
- A sleeping computer cannot be reached, so set **Keep this computer awake** to **Always** on hosts.

### Sleep and shutdown

| Choice | What happens |
| --- | --- |
| **While agents work** | The computer does not go to sleep while agents work or wait. This is the default. |
| **Always** | The computer does not go to sleep as long as the node runs, so the grid can always reach it. The screen may turn off. |
| **Never** | Only the settings of the computer count. |

Except with **Never**, AgentGrid also holds back a shutdown while agents work, as far as the system allows it:

| System | Sleep | Shutdown |
| --- | --- | --- |
| Windows | Prevented. A laptop with modern standby on battery can still sleep a few minutes after its usual time. | While AgentGrid is open, Windows shows that agents work and asks whether to shut down anyway. A background service cannot hold it back. |
| Linux | Prevented with a lock of systemd. | Refused for normal users as long as the lock is held. On some systems the policy only allows the lock against sleep. |
| macOS | Prevented. | While AgentGrid is open and agents work, it interrupts the shutdown once to save the tasks. A background service cannot hold it back. |

No program can stop a closed lid, the power button, a forced update or a power cut. Work that was interrupted continues when the node runs again.

## Updates

AgentGrid tells you at the top left when a new release is on GitHub. **Update** loads it, checks its signature and installs it when no agent works on this computer. Then it sends the new version to every other computer of the grid, which installs it when no agent works there. A version that does not work is taken back, and **Settings → Computers** shows why.

- This needs a signed release on your computer. A build of your own or from CI does not update others.
- A node from before this feature needs the new version by hand once: replace the programs in its folder and run `agentgrid-node install` again.
- The owner of a computer decides whether it takes updates. Settings, pairings and agents stay as they are.

[Updates](docs/updates.md) has the details.

## State and configuration

AgentGrid stores state under the current user's **LocalApplicationData/AgentGrid** folder (`%LOCALAPPDATA%\AgentGrid` on Windows). **Settings → General** shows the actual location. Set `AGENTGRID_HOME` before starting the app or node to use another root; both must use the same root to share a local node.

If you use a custom root with a background service, ensure that service's environment also defines `AGENTGRID_HOME`; setting it only in your interactive terminal does not configure the service environment.

| Location under that root | Content |
| --- | --- |
| `node/node.json` | Host identity, address, port, owner limits, registered agents and orchestrator recovery settings. Prefer the wizard or **This computer** to edit these. |
| `node/` | Certificate, local token, trusted masters, pairing state and master-imposed limits. |
| `node/tasks`, `node/projects`, `node/work` | Tasks that are not finished and the outcome of the last 40, transferred project snapshots and isolated workspaces. |
| `node/files`, `node/attached` | Transferred prompt files and copies exposed to agents. |
| `master/master.json` | Saved computers, projects, node choices, scheduled tasks and desktop preferences. |
| `master/pasted` | Temporary pasted prompt material. |
| `master/updates`, `master/release` | Files of this version for other systems, and a new version that is being installed. |

State contains credentials and project material. Keep it private and back it up securely if you need to preserve pairings and host identity. Removing a computer from the desktop grid and revoking a master's authorization on a host are separate operations; use **This computer → Masters → Revoke** or the `revoke` command to remove host-side authorization.

## What a master cannot change

- Agents keep their own settings, sign-ins, skills and MCP servers. AgentGrid reads what they offer and never writes to them.
- The owner of a host decides whether masters may update AgentGrid there. Only files that the publisher of AgentGrid has signed are installed.
- The limits in `node.json` belong to the host. A master can only make them stricter.
- A host starts agents for others only while it has enough free memory and processor time, whatever the master asks for.
- Agents ask before they change something, up to the access level that the host allows.

## Security

All connections, between the master and hosts and between hosts, use TLS with a certificate that is pinned when you pair, and everything after the greeting is compressed. A code works once, for ten minutes. Every master has its own token, which `agentgrid-node revoke` removes.

A paired master can run agents on the host with the rights of the user who installed it, or as administrator when the owner has [turned that on](#questions-of-windows-for-administrator-rights), so pair only your own computers. To reach a host across the internet, use Tailscale instead of opening a port, and keep **Only over Tailscale** on.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| No agents appear | Run `agentgrid-node agent list`; verify that the agent's own program works and is signed in as the node user. Register `path=<file>` for a missing executable, enable disabled agents, then **Look for agents**. **Install agents…** shows what is missing. |
| Pairing fails or a host stays offline | Check that the node is running, remote listening is enabled, and the code is fresh. Run `agentgrid-node firewall` on the host, or look for a notice under **Settings → This computer**; see [Firewall](docs/agents.md#firewall). The message in the app says which addresses were tried and what happened. With **Only over Tailscale**, the master has to be connected to the same Tailscale network. |
| A computer is outdated or keeps its old version | **Settings → Computers** shows how far its update is and what is wrong. A version without updates needs the new programs by hand once, see [Updates](docs/updates.md). |
| The node does not start with Windows | Open the Windows event viewer, **Application**, source `AgentGridNode`. It says what the problem was. |
| **Look for computers** finds nothing | On the other computer, turn on **Other computers may connect** and check its [firewall](docs/agents.md#firewall). Both must be in the same network. Guest Wi-Fi often keeps computers apart. |
| Tailscale stays disconnected | Open Tailscale itself and sign in there. On Linux run `sudo tailscale up`. Then choose **Check again**. |
| A task waits while Windows asks for administrator rights | See [Questions of Windows for administrator rights](#questions-of-windows-for-administrator-rights). |
| No word is marked in the prompt | Press the right mouse button in it and turn the spell check on. Without that entry, the computer has no dictionary. **Settings → General** says how to install one on Linux, see [Spelling](#spelling). |
| A computer in the cloud stays asleep after **Wake up** | Open its session. When the environment was replaced, it asks for a sign-in and shows a new pairing code. The Tailscale of your computer has to be connected as well. |
| No orchestrator is ready | Add a ready node in **Settings → Orchestrators**. For a project task, clone the project to its host through the **Project** tab. |
| Work waits despite available agents | Check host and master concurrency limits, CPU load, free memory and node worker eligibility. An empty battery in front of an agent means that its account has no usage left, see [When a computer is busy](#when-a-computer-is-busy-or-an-agent-has-no-usage-left). |
| A task is paused | The disk of its computer is full, see [When a disk is full](#when-a-disk-is-full). |
| No notification appears | Look at **Settings → Notifications** and choose **Show an example**. The task on the screen has none while the window is in front. |
| A model is missing | The installed version of the agent decides which models there are. [Update it](#update-agents) when **Settings → Nodes** shows a newer one, and then choose **Look for agents**. |
| Tools are missing | Configure them in the agent's own installation/account and choose **Look for agents**. Check the node's displayed probe/error details. |
| Git or pull request operations fail | Run Git or `gh auth status` as the user on the selected project host; check remote credentials, repository state and network access. |
| Closing the app stops the local node | It was embedded. Install the background service to keep it independent of the app. |
| Service cannot find an agent | Check the service user's sign-in and executable path. Linux/macOS capture `PATH` during install; register an explicit path or reinstall from the correct environment. |
| The node is already running | Use the existing node or stop its service/foreground process before starting another against the same state. |

## Build

Install the SDK selected by [global.json](global.json) (**.NET 11.0.100**, with `latestFeature` roll-forward), then run from the repository root:

```text
dotnet restore AgentGrid.slnx
dotnet build AgentGrid.slnx -c Release
dotnet test --project tests/AgentGrid.Tests -c Release --no-build
dotnet run --project src/AgentGrid.App
```

The tests use **TUnit** with **Microsoft.Testing.Platform**. Repository automation and agents should run or inspect them through **Mtpunittestmcp**, and use TUnit assertions for new tests.

To exercise the node from source, pass commands after `--`, for example:

```text
dotnet run --project src/AgentGrid.Node -- help
dotnet run --project src/AgentGrid.Node -- setup
dotnet run --project src/AgentGrid.Node -- run
```

### Publish native programs

Native AOT publishing requires the target platform's native build toolchain. Build on the target operating system; an optional runtime identifier selects the target architecture supported by that environment.

```text
dotnet run build/publish.cs
dotnet run build/publish.cs win-x64
```

The first command selects the current runtime. Output goes to `artifacts/<runtime>/` and contains both `AgentGrid` and `agentgrid-node`. CI publishes `win-x64`, `linux-x64` and `osx-arm64` on their matching systems. This is executable publishing; the solution is not currently distributed as NuGet packages.

See [Release](docs/release.md) for the signed installers and WinGet.

To run the message-processing benchmarks:

```text
dotnet run --project benchmarks/AgentGrid.Benchmarks -c Release
```

| Folder | Content |
| --- | --- |
| `src/AgentGrid.Core` | Messages between hosts, the client and the pairing. |
| `src/AgentGrid.Engine` | Agents, limits, projects and the orchestrator. |
| `src/AgentGrid.Node` | The node program and its services. |
| `src/AgentGrid.App` | The desktop program. |
| `tests/AgentGrid.Tests` | TUnit tests for the protocol, engine, desktop models and node. |
| `benchmarks/AgentGrid.Benchmarks` | BenchmarkDotNet measurements. |
| `build/publish.cs` | Native publishing for both programs. |
| `branding` | Hero, logo and application/package artwork. |

## License

[MIT](LICENSE)
