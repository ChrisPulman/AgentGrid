# Control AgentGrid from Microsoft Teams

The Teams bot sends authorized commands to a running AgentGrid Master through a separately hosted HTTPS relay. The Master makes outbound connections to the relay; you do not expose the desktop Master's port to the internet. One relay serves one Master. This integration supports personal bot chats and explicit bot mentions in team channels in the configured Microsoft Entra tenant, using the public Microsoft cloud.

## Start in AgentGrid

Open **Settings → General → Connections → Microsoft Teams**. Nothing is deployed, installed or granted automatically.

**If your organisation already has a relay**, enter the trusted HTTPS root URL and relay credential. Select **Check relay**. This authenticates to `POST /master/setup` and fills the tenant and application IDs without acquiring a session or checking the bot's access to Microsoft. Select **Use my Azure account** to read your tenant and user object IDs from an existing Azure CLI sign-in. A mismatched tenant is rejected. If the CLI is unavailable, enter the IDs manually. Review project permissions and select **Add or update access**. Check the project, user ID and permissions in the list before selecting **Connect**.

To change access, disconnect first. Enter the same project and user ID and select the full set of permissions you want to keep. **Add or update access** replaces that entry in place. **Remove project grant** deletes one entry. The status below the list confirms the change and tells you when no grants remain. Editing the list alone does not start a connection.

**For the first installation**, expand **Set up a bot or create the Teams app**.

1. Use **App registrations** to create a single-tenant application. Fill in its application and tenant IDs.
2. Choose **Save relay kit**. Extract `AgentGrid.Relay.zip` into an empty folder. The standalone .NET 11 project includes the two public IDs, a Dockerfile and a README. It needs no AgentGrid checkout. The app secret and Master key must be configured on the host. Use **Generate credential** then **Copy credential** to set the latter. Clear the clipboard after copying. Keep the Master window open until the credential is safely stored.
3. Host the relay behind HTTPS. Enter its root URL and use **Check relay**. Choose **Save Azure template** to prepare the F0 single-tenant Azure Bot and Teams channel for this endpoint. **Azure custom deployment** opens the portal for review. Load the saved JSON and check the subscription and resource group before choosing to deploy. Each generated template uses a new resource name. Reuse your original template for updates. Hosting charges may apply.
4. Enter your publisher website, privacy policy and terms URLs. **Save Teams ZIP** creates the app with both icons. In Teams Work, open **Apps → Manage your apps → Upload an app**. Follow your organisation's app approval process. Only upload `AgentGrid.zip`, never the relay kit.
5. Add a project grant, connect, and send `help` to the bot in a personal chat to verify delivery.

The following sections give equivalent administrative and command-line steps.

## Register and deploy

1. In Microsoft Entra ID, register an application with **Accounts in this organizational directory only**. Record its **Application (client) ID** and **Directory (tenant) ID**. Create a client secret and retain its **value**, expiry and rotation plan in your deployment secret store.
2. Create an **Azure Bot** resource using the existing registration and **Single Tenant** identity type. Enable its **Microsoft Teams** channel. Set its messaging endpoint to `https://your-relay.example/api/messages`. Follow Microsoft's [bot identity setup](https://learn.microsoft.com/en-us/microsoftteams/platform/bots/how-to/authentication/auth-flow-bot) and [Teams channel setup](https://learn.microsoft.com/en-us/azure/bot-service/channel-connect-teams).
3. Publish `src/AgentGrid.TeamsRelay` to a host with a valid public HTTPS certificate. Configure the following environment variables using the hosting service's secret/configuration mechanism. Never put secrets in the app package, Git, screenshots or command history.

| Variable | Value |
| --- | --- |
| `Teams__TenantId` | Entra directory GUID |
| `Teams__AppId` | Entra application/client GUID; also the manifest bot ID |
| `Teams__AppSecret` | Client secret **value**, not secret ID |
| `Teams__MasterKey` | Independently generated random base64 credential of at least 32 characters; enter the same value in the Master |

For local development, run `dotnet run --project src/AgentGrid.TeamsRelay` behind an HTTPS development tunnel. For deployment use `dotnet publish src/AgentGrid.TeamsRelay -c Release` and your normal ASP.NET Core process host. Preserve the request authorization headers through your proxy. The public endpoint must expose `/api/messages`, `/master/setup`, `/master/poll`, `/master/reply` and `/master/disconnect`. `/health` is a reachability check. A successful health request does not prove bot credentials or Teams channel setup work. Teams requires externally reachable HTTPS resources; the app ZIP does not host the relay. See [Microsoft's app package guidance](https://learn.microsoft.com/en-us/microsoftteams/platform/concepts/build-and-test/apps-package).

The relay validates Bot Connector authentication and tenant identity. Do not disable validation to make a tunnel work. This implementation does not require delegated Microsoft Graph permissions, user OAuth, SSO, message history access or resource-specific consent to read all channel messages. Do not grant such scopes for this integration.

## Build the Teams app package

From the repository root with its pinned .NET SDK:

```powershell
dotnet run --project build/teams -- <bot-app-id> https://your-site.example https://your-site.example/privacy https://your-site.example/terms
```

Use real, published website, privacy and terms URLs appropriate to your deployment. This creates `artifacts/teams/AgentGrid.zip` containing `manifest.json`, `color.png` and `outline.png` at ZIP root. The package includes an original grid symbol at the required 192×192 and 32×32 sizes from `build/teams/color.png` and `build/teams/outline.png`. To use your organization's reviewed icons, append `<color.png> <outline.png> [output.zip]`. The outline should be white on transparency. The generator checks PNG headers and dimensions and refuses to overwrite an existing ZIP. It does not validate full image contents, artwork requirements or the complete Microsoft schema. The manifest pins schema 1.25, enables `personal` and `team` bot scopes, and requests no Graph/RSC scopes or SSO.

Review the manifest and icons offline, then import the ZIP into **Developer Portal for Teams** and validate it before deployment. Microsoft documents the [manifest schema](https://learn.microsoft.com/en-us/microsoftteams/platform/resources/schema/manifest-schema) and [app packaging](https://learn.microsoft.com/en-us/microsoftteams/platform/concepts/build-and-test/apps-package). Upload through your organization's approved custom app process. A Teams administrator may need to permit custom app upload and approve the app. App installation alone does not grant project access in AgentGrid.

## Connect and grant access

Open **Settings → General → Connections → Microsoft Teams** in the Master. The setup walks through relay deployment, connection and access grants.

Enter the relay's HTTPS base URL, the matching relay credential and your tenant GUID. Add a grant for each **project** and **Entra user object ID** that may use it. Use the user's object ID from this tenant, not an email address, display name, Teams conversation ID or app ID. Select the allowed actions: **Start**, **Steer**, **Approvals**, **Results**, **Shared memory**, and channel use. Grant only the actions and projects needed. A new grant for the same user/project replaces that draft grant.

Choose **Connect** after reviewing the grants. Connection locks the draft grants; **Disconnect** stops access and allows editing. Closing setup leaves the connection active until the Master exits. The credential is session-only and its editor clears after connect/disconnect; reconnect after a restart. Existing desktop agent access settings and provider permission prompts still apply. Teams access does not approve cloud export or bypass separate export consent.

Channel use makes replies and permitted results visible to channel members. Enable it only for projects whose information may be shared there. Results and shared-memory grants can disclose project information outside the desktop; review them separately from permission to start work.

## Commands

In a personal bot chat, send a command directly. In a team channel, mention the bot explicitly before the command. Group chats and ambient channel message ingestion are not supported.

| Command | Action |
| --- | --- |
| `help` | Show commands |
| `projects` | List projects available to this user |
| `use <name or project GUID>` | Select an authorized project |
| `start <task>` | Start a new task |
| `status` | Inspect the current task |
| `workers` | Inspect worker lanes |
| `steer <message>` | Steer the current task |
| `worker <lane number> <message>` | Steer the orchestrator with the selected worker as context |
| `followup <message>` | Continue after completion in the same project, reusing the previous task ID |
| `new` | Forget the completed thread's task binding |
| `approve <ticket>` / `deny <ticket>` | Answer a permission request; cards also offer these actions |

Plain text starts a task when idle, steers it while active and follows up after completion. Review the target project before sending it. Conversation/task bindings are session-scoped and disappear on disconnect or restart; reselect a project afterward. An approval requires the relevant grant and a current valid ticket.

## Troubleshooting and operational limits

| Symptom | Check |
| --- | --- |
| App upload is unavailable | Ask the Teams administrator about custom app policies and organizational approval. |
| Bot cannot be reached | Verify DNS, TLS, tunnel lifetime, `/api/messages`, Azure Bot endpoint and enabled Teams channel. |
| Relay rejects Teams requests | Verify the client ID, tenant ID, secret value/expiry and public cloud registration. Keep authentication enabled. |
| Master cannot connect | Verify relay base URL, outbound HTTPS, matching Master credential and proxy routing for both `/master` endpoints. |
| No projects or access denied | Check the user's tenant object ID, exact project grant and action permissions; disconnect before editing grants. |
| Channel message is ignored | Mention the bot and enable channel use for that user/project. |
| Task context disappears | Reconnect/reselect after Master or relay restart; bindings are not durable. |
| Approval fails | Check the Approvals grant, ticket expiry/state and whether the original task is still waiting. |

Keep the relay and Master running for delivery. This is not an offline queue or a multi-Master service. Rotate bot secrets before expiry and rotate the shared Master credential in both locations together. Use private deployment logs and monitor availability without recording command bodies or credentials unnecessarily. Real tenant installation, bot delivery and permission-card behavior require validation in a Teams tenant; offline package checks cannot establish them.

## Session limits

Run a single relay instance. Its mailbox, delivery history and reply routes live in memory. A Master holds a renewable 30-second lease. After a relay restart or interruption, send `status` to refresh the reply route. Missed notifications are not durably queued. Reconnecting the Master starts a fresh session and clears conversation bindings. The Master keeps up to 256 bindings and the last 4,096 activity IDs per session.

Shared memory requires an explicit grant. Teams tasks keep cloud memory export disabled. Status updates omit provider diagnostics. Only the Results grant permits the final answer to be returned. Review free-form questions and sensitive permission prompts on the desktop.
