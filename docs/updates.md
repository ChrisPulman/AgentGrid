# Updates

Open **AgentGrid updates** beside Settings, on the compact rail or through **Settings → General → Updates**. The same window shows the release, progress, install and restart controls. Hover over an icon to see its action. Closing the window keeps the offer available. The clock postpones it until restart.

Choose **Check for updates** to check manually. Use **Include preview releases** only on computers where you intend to test previews. Changing channels clears the previous offer. See [release channels and recovery](release-channels.md).

## Upgrade to 0.9.0

Finish current work first. Versions 0.7.0, 0.8.0 and 0.9.0 use protocol 5. Version 0.6.0 used protocol 4. An older protocol 5 node can connect but ignore the new device selection and queue deadline. Upgrade all hosts before using these features. Keep the complete archive together, including the native audio library. Update the Master, then check every participating host under **Settings → Computers**. Confirm matching versions and provider readiness before starting a task. If the installed build cannot accept the update, install the matching [release package](https://github.com/ChrisPulman/AgentGrid/releases) locally.

Stable builds can distribute signed updates to participating hosts. Select preview updates separately for each host.

**Once by hand:** a node from before this feature knows nothing about updates. Install the new version on each of those computers once. The master names them under **Settings → Computers**.

## What happens

1. The master connects to a host and compares the versions. A host with an older one gets the signed list of files of the new version.
2. The host checks the signature and asks for the files it does not have. The master sends them over the connection of the grid, so the host needs no internet access. A transfer that breaks off goes on with the next connection.
3. The host checks every file, then tries the new programs with a copy of its settings, while the old ones still work.
4. It waits until no agent works, and until nobody uses the AgentGrid window on that computer. Work from others waits after some time, so that a busy host gets its update too. **Update now** stops the agents instead. When AgentGrid is closed before that, it installs the version on its way out.
5. It replaces its programs and starts again. The master connects again by itself, and tasks go on.
6. The new version has one minute to prove that it works. If it stops three times, does not answer, or its window does not open, the old version comes back, and the master shows why. That version is not tried again until you choose **Try again**.

Computers that only help are updated first, one after the other, and the ones with orchestrators follow.

| Situation | What happens |
| --- | --- |
| The host is off or offline | It gets the version when it connects again. |
| A transfer broke off and automatic updates are off | **Settings → Computers** offers **Update** again, which sends only what is missing. |
| The computer does not have the address that its owner chose for the node | The node starts and serves its own computer until the address is back. |
| The host is newer than the master | It keeps its version. A host never goes back to an older version of a master. |
| Two masters have different versions | The newer one counts. |
| The power fails in the middle | The next start finishes the change or takes it back. On Windows there is an instant without a program in its place. After a power cut in that instant, install AgentGrid there again. |
| The versions cannot talk to each other | The host takes the update, but no work until it is done. |
| The new version does not work on a host | The host goes back to the old one and says what was wrong. It remembers every version that failed until a newer one works. |

## Where the files come from

- **Releases only.** The files must be on the list that the release workflow signs. A build of your own or from CI has no such list, so it never updates another computer. **Settings → General** says whether yours has one.
- **Computers like yours** get the files from your own program folder.
- **Other systems** need other files. The master downloads them once from the release with the same version on GitHub and keeps them for the next host.

## Your choices

| Place | Choice |
| --- | --- |
| Master: **Settings → General → Updates** | **Keep the other computers up to date** is on. Off means that you start each update under **Settings → Computers**. |
| Host: **Settings → This computer**, or `agentgrid-node updates <automatic, ask or never>` | **Newer versions from masters**: install when no agent works, ask first, or never. Only the owner of the host can change it. |
| Host that asks first: a notice in the AgentGrid window, or `agentgrid-node update` | Installs the version that waits. |

## How each system replaces its programs

| Installation | Who does it |
| --- | --- |
| Windows with the background service | The service, because the program folder belongs to administrators. It checks the signature and every file again. |
| Windows, installed without the service | You. AgentGrid shows **Install**, and Windows asks once for permission. |
| Windows, Linux or macOS in a folder of the user | The node or the desktop program itself. |
| Linux or macOS in a folder of root | Nobody. The master says so. Install the new version there by hand. |

The old files wait in the folder `agentgrid-update` next to the programs until the new version has proven itself. The Windows installer replaces programs that a master has brought, so WinGet and masters can be mixed.

## Safety

- The list is signed with the certificate that also signs the Windows programs. Every program knows the name in that certificate and the authority behind it. A master cannot send anything else, not even one that is paired.
- Settings, sign-ins, pairings and limits stay as they are. A master cannot change whether a host accepts updates.
- An update never touches Claude Code, Codex or any other agent.

[Release](release.md) explains how the list is made and how the build proves all this on Windows, Linux and macOS.
