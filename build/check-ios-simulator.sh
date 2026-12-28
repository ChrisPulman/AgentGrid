#!/usr/bin/env bash
# Run only on a disposable macOS runner. Never reuse or shut down an existing simulator.
set -euo pipefail
tools=$(mktemp -d)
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
cleanup() {
  if [[ -n "${server:-}" ]]; then
    kill "$server" || true
  fi
  xcrun simctl shutdown "$id" || true
  xcrun simctl delete "$id"
}
trap cleanup EXIT
xcrun simctl bootstatus "$id" -b
xcrun simctl launch "$id" com.apple.Preferences
"$appium" --address 127.0.0.1 --port 4723 --log-level info >"$tools/appium.log" 2>&1 &
server=$!
for attempt in {1..30}; do
  if curl -fsS http://127.0.0.1:4723/status >/dev/null; then
    break
  fi
  sleep 1
done
export AGENTGRID_TEST_SIMULATOR="$id"
if ! dotnet test --project tests/AgentGrid.Tests -c Release --no-build \
    --treenode-filter '/*/*/LiveIosWorkspaceTests/SimulatorWorkspace' --output Detailed; then
  tail -100 "$tools/appium.log"
  exit 1
fi
test -s "$AGENTGRID_PICTURES/ios-portrait.png"
test -s "$AGENTGRID_PICTURES/ios-landscape.png"
