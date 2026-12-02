#!/usr/bin/env bash
# Copyright (c) 2026 Jianbin Liu.
#
# Regression tests for the stale plugin cleanup guard in deploy_unity_plugins.sh.
# The deploy script runs against a missing install root, so it stops right after cleanup.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
fake_repo="$work/repo"
mkdir -p "$fake_repo"
cp "$repo_root/deploy_unity_plugins.sh" "$fake_repo/"
failures=0

seed() {
  local plugins="$1" asset install
  asset="$(dirname "$plugins")"
  install="$(dirname "$asset")"
  mkdir -p "$plugins" "$install/StreamingAssets/Ros2ForUnity/share" "$asset/StreamingAssets"
  if [[ ! -e "$plugins/Linux/x86_64" ]]; then
    mkdir -p "$plugins/Linux/x86_64"
    touch "$plugins/Linux/x86_64/native.so"
  fi
  touch "$plugins/managed.dll" "$plugins/metadata_ros2cs.xml" "$plugins/user.txt" \
    "$install/StreamingAssets/Ros2ForUnity/share/index" "$asset/StreamingAssets/legacy"
}

outputs_present() {
  local plugins="$1" asset install
  asset="$(dirname "$plugins")"
  install="$(dirname "$asset")"
  [[ -f "$plugins/managed.dll" && -f "$plugins/metadata_ros2cs.xml" && -f "$plugins/user.txt" &&
     -f "$install/StreamingAssets/Ros2ForUnity/share/index" && -f "$asset/StreamingAssets/legacy" ]]
}

outputs_removed() {
  local plugins="$1" asset install
  asset="$(dirname "$plugins")"
  install="$(dirname "$asset")"
  [[ ! -e "$plugins/managed.dll" && ! -e "$plugins/metadata_ros2cs.xml" && -f "$plugins/user.txt" &&
     ! -e "$plugins/Linux/x86_64/native.so" && ! -e "$install/StreamingAssets/Ros2ForUnity/share" &&
     ! -e "$asset/StreamingAssets" ]]
}

run_deploy() {
  "$fake_repo/deploy_unity_plugins.sh" "$1" "$work/missing-install" 2>&1 || true
}

report() {
  local name="$1" ok="$2" output="$3"
  if [[ "$ok" == "yes" ]]; then
    echo "PASS $name"
  else
    echo "FAIL $name"
    printf '%s\n' "$output" | tail -n 3
    failures=$((failures + 1))
  fi
}

expect_allowed() {
  local name="$1" plugins="$2" output ok=no
  output="$(run_deploy "$plugins")"
  plugins="${plugins%/}"
  if ! grep -q "Refusing" <<<"$output" && outputs_removed "$plugins"; then ok=yes; fi
  report "$name" "$ok" "$output"
}

expect_refused() {
  local name="$1" plugins="$2" output ok=no
  output="$(run_deploy "$plugins")"
  if grep -q "Refusing" <<<"$output" && outputs_present "$plugins"; then ok=yes; fi
  report "$name" "$ok" "$output"
}

staging="$fake_repo/install/asset/Ros2ForUnity/Plugins"
seed "$staging"
expect_allowed "staging asset first build" "$staging/"

with_metadata="$work/a/Assets/Ros2ForUnity/Plugins"
seed "$with_metadata"
touch "$work/a/Assets/Ros2ForUnity/metadata_ros2_for_unity.xml"
expect_allowed "asset with metadata" "$with_metadata"

other="$work/b/Assets/OtherAsset/Plugins"
seed "$other"
expect_refused "other asset without metadata" "$other"

same_name="$work/c/Assets/Ros2ForUnity/Plugins"
seed "$same_name"
expect_refused "Ros2ForUnity name outside staging without metadata" "$same_name"

runtime="$work/d/Assets/Ros2ForUnity/Runtime"
seed "$runtime"
touch "$work/d/Assets/Ros2ForUnity/metadata_ros2_for_unity.xml"
expect_refused "non-Plugins directory inside an asset" "$runtime"

metadata_dir="$work/e/Assets/Ros2ForUnity/Plugins"
seed "$metadata_dir"
mkdir -p "$work/e/Assets/Ros2ForUnity/metadata_ros2_for_unity.xml"
expect_refused "metadata path is a directory" "$metadata_dir"

outside="$work/outside"
mkdir -p "$outside" "$work/f/Assets/Ros2ForUnity/Plugins/Linux"
touch "$outside/keep.so" "$work/f/Assets/Ros2ForUnity/metadata_ros2_for_unity.xml"
if ln -s "$outside" "$work/f/Assets/Ros2ForUnity/Plugins/Linux/x86_64" 2>/dev/null &&
   [[ -L "$work/f/Assets/Ros2ForUnity/Plugins/Linux/x86_64" ]]; then
  linked="$work/f/Assets/Ros2ForUnity/Plugins"
  seed "$linked"
  output="$(run_deploy "$linked")"
  ok=no
  if grep -q "Refusing" <<<"$output" && outputs_present "$linked" && [[ -f "$outside/keep.so" ]]; then ok=yes; fi
  report "native directory is a symbolic link" "$ok" "$output"
else
  echo "SKIP native directory is a symbolic link (symbolic links are not available)"
fi

if [[ "$failures" -ne 0 ]]; then
  echo "$failures cleanup guard test(s) failed" >&2
  exit 1
fi
echo "All cleanup guard tests passed"
