# Release

The **ReleaseBuild** workflow builds and tests AgentGrid on every system, signs the Windows files and the list of files for updates with [SafeSign](https://github.com/glennawatson/SafeSign), packs everything, publishes a GitHub release and sends it to WinGet.

## Bundled computer testing server

Desktop RID builds embed a self-contained, single-file CodexComputerRunMCPServer executable in Master, together with its SHA-256 manifest and MIT license. End users need no .NET runtime, package manager, separate server installation or runtime download. The existing signed Master, installer and update manifest cover these embedded bytes; the extracted helper does not have its own Authenticode signature.

`build/computer-run.json` pins the approved upstream repository to a full commit ID. Updating that dependency requires reviewing the upstream commit and changing this pin. Build preparation fetches that exact commit, verifies the clean checkout and publishes it with AgentGrid's SDK from the AgentGrid working directory. Upstream sources are cached outside this repository to keep AgentGrid's parent analyzer configuration from changing upstream compilation. Build machines need Git, network access to the pinned source and NuGet feeds, and the SDK selected by `global.json`.

Both `dotnet run build/publish.cs <rid>` and direct `dotnet publish src/AgentGrid.App -c Release -r <rid>` prepare and embed the bundle. Supported RIDs are `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `osx-x64` and `osx-arm64`. Ordinary builds without a RID stay offline. Master publish requires a build; `--no-build` is rejected because it could retain resources from an older pin. A local checkout can replace fetching with `-p:ComputerRunSourceRoot=/path/to/CodexComputerRunMCPServer`, but it must be clean and at the exact pinned commit.

CI and release builds run `dotnet run build/check-computer-run.cs <rid>` after publishing. The check verifies the compiled Master's three embedded resources against the staged bundle, checks the manifest against the pin and payload hash, launches the self-contained executable with an empty runtime location, initializes MCP, and requires exactly the restricted testing catalog. It never invokes desktop or browser actions. Packaging, installer and update file lists retain the existing layout because the helper is inside Master.

| File | For |
| --- | --- |
| `AgentGrid-<version>-x64.msi`, `AgentGrid-<version>-arm64.msi` | The Windows installer with the desktop program and the node |
| `agentgrid-<version>-win-x64.zip`, `agentgrid-<version>-win-arm64.zip` | The same programs without an installer |
| `agentgrid-<version>-linux-x64.tar.gz`, `agentgrid-<version>-linux-arm64.tar.gz` | Linux |
| `agentgrid-<version>-osx-arm64.tar.gz` | macOS on Apple silicon |
| `AgentGrid-<version>-android.apk` | Signed Android companion for ARM64 and x86-64, Android 8.0 or later |
| `SHA256SUMS.txt` | The checksums of these files |

## Android signing

Published releases require an Android APK. The desktop trial run with `publish=false` skips mobile signing. Configure these GitHub Actions secrets in the **release** environment.

| Secret | Contents |
| --- | --- |
| `ANDROID_KEYSTORE_BASE64` | Base64 of the encrypted PKCS#12 release keystore with alias `agentgrid` |
| `ANDROID_KEYSTORE_PASSWORD` | Password for the store and private key |

Keep a separate secure backup of the key and password. Existing installations need the same signing identity for updates. Never commit the key or put its password in command arguments. The certificate fingerprint in `build/android-release.ps1` is public.

ReleaseBuild installs Android SDK platform `platforms;android-37.0`, Build Tools `37.0.0`, JDK 21 and the Android workload. The build step receives no release credentials. The signing step aligns the APK, signs with Android Build Tools, then verifies the signature, pinned certificate, application ID, release mode, version and ARM64 support. A failed check blocks publication. The desktop updater manifest remains separate. The publish job adds the verified APK to the release checksums.

The numeric Android version code is `major × 1000000 + minor × 1000 + patch`. Minor and patch must be below 1000. For example, 0.8.0 uses code 8000. The APK added to v0.7.0 has its own SHA-256 file because the desktop checksums were already published.

iOS distribution is deferred until Apple signing credentials and a matching provisioning profile are available.

## Set up Windows signing once

Signing uses a Certum certificate in the SimplySign cloud. Add these secrets on GitHub under **Settings**, **Secrets and variables**, **Actions**:

| Secret | Value |
| --- | --- |
| `CERTUM_USER_ID` | The email address of the SimplySign account |
| `CERTUM_OTP_URI` | The `otpauth://` line inside the QR code that Certum shows when the SimplySign app is activated |
| `CERTUM_CERT_FINGERPRINT` | The SHA-256 fingerprint of the certificate. It is only needed when the account has several |

Whoever has `CERTUM_OTP_URI` can sign with your certificate, so keep it only in the secrets. The job that signs uses the environment `release`. Store the secrets there and add yourself as a required reviewer to approve every signing.

The workflow signs `AgentGrid.exe`, `agentgrid-node.exe` and the installers. The graphics libraries already have the signature of Avalonia or Microsoft and keep it. Every signature has a time stamp, so it stays valid when the certificate expires. SafeSign does not sign programs for Linux and macOS.

## The list for updates

Every package contains `agentgrid.update` next to the programs. It names the files of this version for all systems with their SHA-256 hashes and has a signature from the same certificate. A master sends a node only files of this list, and a node installs only those. The programs trust the publisher's name in the certificate together with Certum's root certificate, which is built into them. A new certificate from Certum with the same name needs no change, but one from another authority or with another name does: older versions would refuse the update.

The workflow keeps this order, because the list describes the finished files:

1. Sign the Windows programs.
2. Write and sign the list with `build/list-update.cs`, which then reads it as a node does.
3. Pack for all systems.
4. Sign the installers.
5. Check the packages with `build/check-packages.cs`. The released Windows node has to accept the list, and it has to refuse the same list from a stranger with the same name.
6. Install, update and remove the installer. It also has to replace programs that a master has updated in the meantime.

## Publish a version

Start **ReleaseBuild** under **Actions**, or:

```text
gh workflow run ReleaseBuild.yml -f version=1.0.0
```

Add `-f publish=false` to try it. The signed files are then only kept with the run, and their version has the number of the run, such as `1.0.0-rc.12`. It is older than `1.0.0` and newer than the trials before it, so nodes update from one to the next. Windows Installer only sees `1.0.0`: remove a trial version before you install another one or the release with the same number.

## WinGet

WinGet installs the signed installer from the GitHub release. Each version needs a description in Microsoft's [winget-pkgs](https://github.com/microsoft/winget-pkgs) repository. The workflow writes it, keeps it with the run as `winget`, and opens the pull request from your GitHub account after the release is public. A trial is never sent.

### Set up WinGet once

The workflow needs a token, because its own one only works in this repository.

1. Open [New personal access token (classic)](https://github.com/settings/tokens/new?scopes=public_repo&description=AgentGrid%20WinGet) on GitHub. Keep only the scope `public_repo` and choose an expiry date.
2. Add the token to this repository as the secret `WINGET_TOKEN`, under **Settings**, **Secrets and variables**, **Actions**.

The token can write to all your public repositories, so keep it only in the secrets. Without it, the release is still published, and the run shows a warning. After you have added or renewed the token, open the run and choose **Re-run job** at **Send to WinGet**.

### Send a version by hand

This uses the account that is signed in to `gh`. It does nothing when the version has already been sent.

```text
gh run download <run> -n winget -D artifacts/winget
dotnet run build/submit-winget.cs <version>
```

To try the description before that, run `winget settings --enable LocalManifestFiles` in an administrator terminal, then `winget install --manifest artifacts/winget/<version>`.

### Install it

A moderator of Microsoft approves each version, which can take some days. When it is merged, everybody can install AgentGrid:

```text
winget install ChrisPulman.AgentGrid
```

The installer adds AgentGrid to the start menu and `agentgrid-node` to the path. Run `agentgrid-node install` in an administrator terminal to keep the node running in the background. An update restarts that service, and removing AgentGrid removes it. Settings are kept.

## Try the scripts

`build/sign.cs` and `build/list-update.cs` can use a certificate file in place of Certum. `build/test-certificate.cs` makes one:

```text
dotnet run build/test-certificate.cs artifacts/test "AgentGrid Test"
SAFESIGN_PROVIDER=file SAFESIGN_CERT_FILE=artifacts/test/publisher.pfx UPDATE_ROOT=artifacts/test/root.cer dotnet run build/list-update.cs 1.0.0 artifacts/win-x64
dotnet run build/package.cs win-x64 1.0.0
```

No released program accepts such a list.

The **ci** workflow proves on Windows, Linux and macOS that updates work. `build/update-versions.cs` builds native nodes that trust a test certificate, one of them with a mistake. `build/check-update.cs` runs the old one, as a service wherever the build server allows that, updates it from a master, and checks that the settings stay and that the node goes back by itself when the new version does not work.
