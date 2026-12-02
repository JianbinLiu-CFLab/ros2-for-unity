#!/usr/bin/env bash
set -euo pipefail
platform="${1:?test platform is required}"
unity_path="${UNITY_PATH:-unity-editor}"
host_root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
export APPDATA="${APPDATA:-$HOME/.config}"
export LOCALAPPDATA="${LOCALAPPDATA:-$HOME/.local/share}"
export USERPROFILE="${USERPROFILE:-$HOME}"
export HOMEDRIVE="${HOMEDRIVE:-/}"
export HOMEPATH="${HOMEPATH:-$HOME}"
export ProgramData="${ProgramData:-/var/lib}"
export ALLUSERSPROFILE="${ALLUSERSPROFILE:-$ProgramData}"
results="${2:-$host_root/test-results-$platform.xml}"

# Only a results file written by this run counts as evidence.
rm -f -- "$results"
exit_code=0
"$unity_path" -batchmode -nographics -projectPath "$host_root" -runTests -testPlatform "$platform" -testResults "$results" -logFile - || exit_code=$?

fail() {
  echo "$1" >&2
  if [[ "$exit_code" -ne 0 ]]; then exit "$exit_code"; fi
  exit 1
}

[[ -f "$results" ]] || fail "Unity did not write test results: $results (exit code $exit_code)"
test_run="$(grep -o -m 1 '<test-run [^>]*>' "$results" || true)"
[[ -n "$test_run" ]] || fail "Test results are not NUnit XML: $results"
attr() { sed -n "s/.* $1=\"\([^\"]*\)\".*/\1/p" <<<"$test_run"; }
total="$(attr total)"
result="$(attr result)"
echo "$platform result=$result total=$total passed=$(attr passed) failed=$(attr failed) skipped=$(attr skipped)"
if [[ "$exit_code" -ne 0 ]]; then exit "$exit_code"; fi
[[ "$total" =~ ^[0-9]+$ && "$total" -gt 0 ]] || fail "No tests ran: $results"
[[ "$result" == "Passed" ]] || exit 1
