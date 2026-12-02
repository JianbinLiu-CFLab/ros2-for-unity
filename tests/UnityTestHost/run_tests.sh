#!/usr/bin/env bash
# Requires python3 to validate the NUnit results XML.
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
check=0
python3 - "$results" "$platform" <<'PY' || check=$?
import sys
import xml.etree.ElementTree as ET

path, platform = sys.argv[1], sys.argv[2]
try:
    root = ET.parse(path).getroot()
except (ET.ParseError, OSError) as error:
    sys.exit(f"Test results are not valid XML: {path} ({error})")
if root.tag != "test-run":
    sys.exit(f"Test results root is <{root.tag}>, not <test-run>: {path}")
attrs = {key: root.get(key, "") for key in ("result", "total", "passed", "failed", "skipped")}
print(platform + " " + " ".join(f"{key}={value}" for key, value in attrs.items()))


def count(key):
    try:
        return int(attrs[key])
    except ValueError:
        return -1


if count("total") <= 0 or count("passed") <= 0:
    sys.exit(f"No tests passed: {path}")
if attrs["result"] != "Passed" or count("failed") != 0:
    sys.exit(1)
PY
if [[ "$exit_code" -ne 0 ]]; then exit "$exit_code"; fi
if [[ "$check" -ne 0 ]]; then exit 1; fi
