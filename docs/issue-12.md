# Review a pull request with GitHub Actions

AgentGrid can review a pull request when it opens or receives a new commit. The bot posts findings on added lines and updates them on the next successful review. A separate manual run can propose a patch for a maintainer to inspect. Neither operation applies changes or pushes commits.

## Prepare the runner and the grid

The [workflow template](https://github.com/ChrisPulman/AgentGrid/blob/main/examples/workflows/agentgrid-review.yml) is inactive until copied into the repository you want reviewed. It targets GitHub.com. Use a **private repository with trusted maintainers** and a dedicated, ephemeral Linux runner. Review [GitHub's secure use guidance](https://docs.github.com/en/actions/reference/security/secure-use) before enabling self-hosted Actions.

1. Create an isolated AgentGrid review host. Give it an empty working folder and one read-only agent, with no additional workers, private project data, credentials for other services or privileged tools. Configure the provider to disable tool use where possible. Treat source text as untrusted input even on your own branches.
2. Pair a dedicated [task CLI](https://github.com/ChrisPulman/AgentGrid/blob/main/docs/issue-11.md) with that host. Put its connection file at `/etc/agentgrid/review-pairing.json`, readable only by the runner account. Use an authenticated private connection. Keep the agent on a different machine from the runner so it cannot read runner credentials.
3. Build and install binaries **from reviewed AgentGrid source**, outside workflow execution. With the matching .NET SDK, run the following commands at the AgentGrid repository root.

```sh
dotnet publish tools/AgentGrid.Review -c Release -r linux-x64 --self-contained -o out/review
dotnet publish src/AgentGrid.Node -c Release -r linux-x64 --self-contained -o out/node
```

Install the review publication under `/opt/agentgrid` and place the published `agentgrid-node` executable there as well. Keep the executables outside the checkout, unwritable by the runner. Use `linux-arm64` on ARM. The workflow uses Bash and absolute Linux paths. Windows and macOS contributors can trigger it in GitHub without installing a runner on their computers.

## Enable reviews for one repository

1. Add the runner label `agentgrid-review`. Restrict its group to this repository and this trusted workflow on the protected default branch. If your plan cannot enforce that isolation, keep the workflow disabled. Never let PR code run on the credentialed runner.
2. Set repository variables `AGENTGRID_REPOSITORY` to the exact `owner/repository`, `AGENTGRID_REVIEW_AGENT` to the installation ID and `AGENTGRID_REVIEW_FOLDER` to the absolute empty folder **on the review host**.
3. Create protected environments named `agentgrid-review` and `agentgrid-fix`. Restrict both to the protected default branch. Require a maintainer's approval for fixes and for reviews of changes from untrusted authors. Review the head SHA and proposed data sharing before approval.
4. Copy the template to `.github/workflows/agentgrid-review.yml` on the default branch. Its automatic event is [pull_request_target](https://docs.github.com/en/actions/reference/workflows-and-actions/events-that-trigger-workflows#pull_request_target). Keep the same-repository checks, never add a PR checkout, and never interpolate PR text into a shell command.
5. Open a small same-repository PR against the default branch. Forks, drafts and Dependabot submissions skip automatic review. Review sends the relative file names and available textual patches to the configured agent. The workflow token stays on the runner. The automatic job receives only pull request write permission for [inline comments](https://docs.github.com/en/rest/pulls/comments).

The reviewer accepts up to ten findings per response, at most one per added line. Repeat deliveries preserve matching notes. A successful new review removes superseded AgentGrid bot notes. Human comments and unrelated bots are outside this cleanup. Binary files and files without GitHub patch data are skipped. Large or truncated diffs need manual review. The runner refuses a combined input above 98,304 JSON characters or 2,000 or more file or comment records.

## Request a follow-up fix

In **Actions → AgentGrid review → Run workflow**, choose the default branch and enter the PR number and full 40-character head commit. Check the values again before approving the **agentgrid-fix** environment. The job receives pull request read permission only. Inspect its suggested diff in the run summary. Verify each hunk in an isolated checkout before manually applying, testing and pushing through your normal review process.

## Recovery

- **No run** — check the exact repository variable, default branch, runner restrictions and environment approvals.
- **Changed head** — the runner rechecks the PR before publishing. Rerun for the latest commit. A newer automatic event cancels an earlier review of the same PR.
- **Invalid output or missing permission** — ensure the agent returns only the requested JSON, has access to the review host and can work without approval. The runner never approves a question. Correct permissions without granting repository contents write access.
- **Cancelled or disconnected** — the runner requests cancellation when interrupted. A hard kill or a broken network can leave a task running. Check the review host and cancel it there. Each fresh run has its own task ID.
- **Disable** — disable the workflow, remove the opt-in variable, revoke the runner's pairing and destroy its private credentials. Existing comments and task history remain until removed.
