#!/usr/bin/env bash
# Run only on a disposable macOS runner. Never reuse or shut down an existing simulator.
set -euo pipefail
tools=$(mktemp -d "${RUNNER_TEMP:?}/agentgrid-ios.XXXXXXXX")
id=""
server=""
wda=""
cleanup() {
  if [[ -n "$server" ]]; then
    kill "$server" || true
    wait "$server" || true
  fi
  if [[ -n "$wda" ]]; then
    kill "$wda" || true
    wait "$wda" || true
  fi
  if [[ -n "$id" ]]; then
    xcrun simctl shutdown "$id" || true
    xcrun simctl delete "$id"
  fi
  rm -rf -- "$tools"
}
trap cleanup EXIT
export APPIUM_HOME="$tools/home"
export AGENTGRID_PICTURES="${RUNNER_TEMP:?}/ios-workspace"
mkdir -p "$AGENTGRID_PICTURES"
npm install --prefix "$tools" --no-audit --no-fund appium@4.1.0
appium="$tools/node_modules/.bin/appium"
"$appium" driver install xcuitest@13.16.1
read -r runtime type < <(xcrun simctl list devices available -j | jq -r '
  [.devices | to_entries[] | select(.key | contains(".iOS-")) |
   .key as $runtime | .value[] | select(.name | startswith("iPad")) |
   select(.deviceTypeIdentifier != null) | [$runtime,.deviceTypeIdentifier]]
  | last | @tsv')
id=$(xcrun simctl create AgentGrid-CI "$type" "$runtime")
app="$tools/SimulatorProbe.app"
mkdir "$app"
cat >"$app/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0">
<dict>
  <key>CFBundleIdentifier</key><string>org.agentgrid.simulatorprobe</string>
  <key>CFBundleExecutable</key><string>SimulatorProbe</string>
  <key>CFBundleName</key><string>SimulatorProbe</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>CFBundleShortVersionString</key><string>1.0</string>
  <key>UIDeviceFamily</key><array><integer>2</integer></array>
  <key>UILaunchScreen</key><dict/>
  <key>UISupportedInterfaceOrientations</key>
  <array>
    <string>UIInterfaceOrientationPortrait</string>
    <string>UIInterfaceOrientationPortraitUpsideDown</string>
    <string>UIInterfaceOrientationLandscapeLeft</string>
    <string>UIInterfaceOrientationLandscapeRight</string>
  </array>
</dict>
</plist>
PLIST
xcrun --sdk iphonesimulator swiftc -parse-as-library -target arm64-apple-ios17.0-simulator \
  -sdk "$(xcrun --sdk iphonesimulator --show-sdk-path)" build/SimulatorProbe.swift -o "$app/SimulatorProbe"
codesign --sign - "$app"
xcrun simctl bootstatus "$id" -b
xcrun simctl install "$id" "$app"
xcrun simctl list devices booted -j | jq -e --arg id "$id" \
  '.devices[][] | select(.udid == $id and .state == "Booted" and .isAvailable) | {name,state,isAvailable}'
# The hosted runner already booted the device via simctl. Avoid a second GUI boot.
# Headless mode may close Simulator windows, so leave local and self-hosted sessions alone.
options=(--address 127.0.0.1 --port 4723)
if [[ "${RUNNER_ENVIRONMENT:-}" == "github-hosted" ]]; then
  # Boot WebDriverAgent separately so Xcode failures are visible before the
  # Master starts a session. Use the driver installation's own WDA revision.
  project=$(find "$APPIUM_HOME" -name WebDriverAgent.xcodeproj -type d -print -quit)
  test -n "$project"
  xcodebuild -version
  echo "Preparing WebDriverAgent for $runtime on $type"
  args=(-project "$project" -scheme WebDriverAgentRunner -destination "platform=iOS Simulator,id=$id"
        -derivedDataPath "$tools/derived" -parallel-testing-enabled NO)
  xcodebuild "${args[@]}" -quiet build-for-testing
  xcodebuild "${args[@]}" test-without-building >"$tools/wda.log" 2>&1 &
  wda=$!
  for attempt in {1..180}; do
    if curl -fs --max-time 2 http://127.0.0.1:8100/status | jq -e '.value.ready == true' >/dev/null; then
      break
    fi
    if [[ "$attempt" == 180 ]] || ! kill -0 "$wda"; then
      tail -100 "$tools/wda.log"
      exit 1
    fi
    sleep 1
  done
  options+=(--default-capabilities '{"appium:isHeadless":true,"appium:webDriverAgentUrl":"http://127.0.0.1:8100"}')
fi
"$appium" "${options[@]}" --log-timestamp --log-level info >"$tools/appium.log" 2>&1 &
server=$!
for attempt in {1..30}; do
  if curl -fs --max-time 2 http://127.0.0.1:4723/status | jq -e '.value.ready == true' >/dev/null; then
    break
  fi
  if [[ "$attempt" == 30 ]] || ! kill -0 "$server"; then
    tail -100 "$tools/appium.log"
    exit 1
  fi
  sleep 1
done
export AGENTGRID_TEST_SIMULATOR="$id"
if ! dotnet test --project tests/AgentGrid.Tests -c Release --no-build \
    --treenode-filter '/*/*/LiveIosWorkspaceTests/SimulatorWorkspace' --output Detailed; then
  grep -v ECONNREFUSED "$tools/appium.log" | tail -100 || true
  if [[ -n "$wda" ]]; then tail -50 "$tools/wda.log"; fi
  exit 1
fi
test -s "$AGENTGRID_PICTURES/ios-portrait.png"
test -s "$AGENTGRID_PICTURES/ios-landscape.png"
