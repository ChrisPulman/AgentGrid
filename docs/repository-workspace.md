# GitHub and Azure DevOps in AgentGrid Master

Choose **Project → Open → GitHub and Azure DevOps**. Search repositories, open a provider page or clone a project without sending your account credentials to a node. For an existing checkout, open **Repository workspace** in the Project panel. The separate [Change requests](change-requests.md) tool still operates on the selected node and supports GitLab.

## Accounts and projects

| Service | Native API access on this computer | What to enter |
| --- | --- | --- |
| GitHub.com | Sign in with `gh auth login` in a terminal. Select the intended CLI account before searching. | Search by name, leave the query empty to list your repositories, or paste an HTTPS repository URL. |
| Azure DevOps Services | Sign in with `az login` using an account that can access the organization. An Azure subscription alone does not grant project access. | Enter the organization name, `https://dev.azure.com/example/` or `https://example.visualstudio.com/`. Search by project or repository name, or paste the repository URL. |

Paste a complete HTTPS repository URL to select the matching provider. Both Azure DevOps address forms are supported. If you entered an Azure organization, it must match the repository. Press **Enter** in the search or organization field to search. Select a result and press **Enter** in the results list to manage it. Changing the query clears the selection so you can review the new destination before cloning.

The GitHub catalog pages through owned repositories, collaborations and organization memberships. Paste a URL to open a public repository outside that list. Use **Find repositories** after changing accounts. The active account must still match the selection before an API operation. Organization policies, product licenses, CLI scopes and repository permissions still apply.

Choose **Clone and open project**, pick the parent folder and check the account, source and destination before confirming. AgentGrid clones on the Master computer, creates a new subfolder named after the repository and opens it as a project. Choose another destination if it already exists. Credentials are supplied to the clone process separately from the URL. Further Git operations use the checkout host's Git credentials. Use the ordinary project picker to open an existing folder or work on a remote host.

GitHub **Issues** and **Pull requests** each show up to 100 recent entries. Use **Open full page** to browse older entries. If cancellation arrives after the clone has finished, AgentGrid shows the checkout folder so you can open it without cloning again.

## Review a change

1. Choose **Manage repository → Pull requests**. Select a row to inspect the description.
2. Choose **View details and review**. Approve the HTTPS origin and sign in to the provider in the integrated browser if needed. Check the browser identity separately from the CLI account.
3. Inspect the diff, checks, comments and review threads on the provider page. Use the provider controls for inline review or return to the repository window to submit an API review. Refresh after work on the branch changes.
4. For an API change choose an action, fill in the displayed fields and select **Review change**. Verify the destination, account and inputs. Only the final confirmation submits the request. An action already received by the service may complete even if you cancel waiting.

```mermaid
flowchart LR
    A[Open project] --> B[Find repositories]
    B --> C[Clone and open]
    B --> D[Manage repository]
    C --> D
    D --> E[Review change]
    E --> F[Confirm API action]
    D --> G[Open full page]
    G --> H[User-only browser]
```

## Supported areas

| Area | GitHub | Azure DevOps |
| --- | --- | --- |
| Work | Create, edit, comment, close or reopen issues and assign Copilot | Create and update work items, change state and add comments |
| Pull requests | Create, comment, approve, request changes, close, reopen, merge or squash | Create, comment, vote and complete with branch policy checks |
| Automation | Dispatch, enable or disable workflows, rerun or cancel runs | Queue pipelines and cancel builds |
| Agents | Start coding tasks and view sessions where available. List and remove repository runners under **Runners**. | View agent pools and enable or disable pool agents |
| Discussions | View categories and discussions, create, edit, reply, close and reopen | Use work item comments or review threads on the PR page |
| Wiki | Enable the repository wiki, then open the full page to create the first page or edit existing ones | Create a project wiki or a page and open the wiki to continue editing |

The API lists are recent snapshots. **Open full page** provides the provider's full lists, filtering, configuration and additional controls. Starting coding tasks or pipelines can use credits. Check the selected runner, agent or workflow before making changes. The GitHub agent service and Azure Pipelines agents have different roles.

## Browser and troubleshooting

The repository browser needs a supported Chromium installation. It has a separate persistent profile and does not import CLI credentials. Agent control is disabled in this browser. Clear cookies or sign out before another user takes over. Page actions are submitted directly to the site, independently of AgentGrid's API confirmation dialog.

If the CLI lacks access, enter a repository address or Azure organization and choose **Repository browser**. Some identity providers require pop-ups, device interaction or redirects outside the supported sign-in hosts. These flows, downloads and file pickers can be unavailable in the embedded browser. For an authorization error, check the account, tenant and organization membership before retrying. For a timed-out change, refresh the page first to avoid sending it twice.
