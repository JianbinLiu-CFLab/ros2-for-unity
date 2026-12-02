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
"$unity_path" -batchmode -nographics -projectPath "$host_root" -runTests -testPlatform "$platform" -testResults "$results" -logFile -
