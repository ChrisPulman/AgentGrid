# Release

The **ReleaseBuild** workflow builds and tests AgentGrid on every system, signs the Windows files with [SafeSign](https://github.com/glennawatson/SafeSign), creates the installers and publishes a GitHub release.

| File | For |
| --- | --- |
| `AgentGrid-<version>-x64.msi`, `AgentGrid-<version>-arm64.msi` | The Windows installer with the desktop program and the node |
| `agentgrid-<version>-win-x64.zip`, `agentgrid-<version>-win-arm64.zip` | The same programs without an installer |
| `agentgrid-<version>-linux-x64.tar.gz`, `agentgrid-<version>-linux-arm64.tar.gz` | Linux |
| `agentgrid-<version>-osx-arm64.tar.gz` | macOS on Apple silicon |
| `SHA256SUMS.txt` | The checksums of these files |

## Set up signing once

Signing uses a Certum certificate in the SimplySign cloud. Add these secrets on GitHub under **Settings**, **Secrets and variables**, **Actions**:

| Secret | Value |
| --- | --- |
| `CERTUM_USER_ID` | The email address of the SimplySign account |
| `CERTUM_OTP_URI` | The `otpauth://` line inside the QR code that Certum shows when the SimplySign app is activated |
| `CERTUM_CERT_FINGERPRINT` | The SHA-256 fingerprint of the certificate. It is only needed when the account has several |

Whoever has `CERTUM_OTP_URI` can sign with your certificate, so keep it only in the secrets. The job that signs uses the environment `release`. Store the secrets there and add yourself as a required reviewer to approve every signing.

The workflow signs `AgentGrid.exe`, `agentgrid-node.exe` and the installers. The graphics libraries already have the signature of Avalonia or Microsoft and keep it. Every signature has a time stamp, so it stays valid when the certificate expires. SafeSign does not sign programs for Linux and macOS.

## Publish a version

Start **ReleaseBuild** under **Actions**, or:

```text
gh workflow run ReleaseBuild.yml -f version=1.0.0
```

Add `-f publish=false` to try it. The signed files are then only kept with the run.

## WinGet

WinGet installs the signed installer from the GitHub release. Each version needs a description in Microsoft's [winget-pkgs](https://github.com/microsoft/winget-pkgs) repository. The workflow writes it and keeps it with the run as `winget`.

1. Publish the release, because Microsoft's checks download the installer.
2. Download the description: `gh run download <run> -n winget -D winget`
3. Try it: `winget settings --enable LocalManifestFiles` in an administrator terminal, then `winget install --manifest winget/<version>`
4. Send it: `winget install Microsoft.WingetCreate`, then `wingetcreate submit winget/<version>`. This opens a pull request from your GitHub account.

When Microsoft has merged it, everybody can install AgentGrid:

```text
winget install ChrisPulman.AgentGrid
```

The installer adds AgentGrid to the start menu and `agentgrid-node` to the path. Run `agentgrid-node install` in an administrator terminal to keep the node running in the background. An update restarts that service, and removing AgentGrid removes it. Settings are kept.

## Try the scripts

`build/sign.cs` can use a certificate file in place of Certum:

```text
SAFESIGN_PROVIDER=file SAFESIGN_CERT_FILE=test.pfx SAFESIGN_CERT_PASSWORD=... dotnet run build/sign.cs artifacts/win-x64
```
