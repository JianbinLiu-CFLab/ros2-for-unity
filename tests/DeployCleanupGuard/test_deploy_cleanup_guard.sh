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
  mkdir -p "$plugins/Linux/x86_64" "$install/StreamingAssets/Ros2ForUnity/share" "$asset/StreamingAssets"
  touch "$plugins/Linux/x86_64/native.so" "$plugins/managed.dll" "$plugins/metadata_ros2cs.xml" "$plugins/user.txt" \
    "$install/StreamingAssets/Ros2ForUnity/share/index" "$asset/StreamingAssets/legacy"
}

outputs_present() {
  local plugins="$1" asset install
  asset="$(dirname "$plugins")"
  install="$(dirname "$asset")"
  [[ -f "$plugins/managed.dll" && -f "$plugins/metadata_ros2cs.xml" && -f "$plugins/user.txt" &&
     -f "$plugins/Linux/x86_64/native.so" && -f "$install/StreamingAssets/Ros2ForUnity/share/index" &&
     -f "$asset/StreamingAssets/legacy" ]]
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
  "${2:-$fake_repo}/deploy_unity_plugins.sh" "$1" "$work/missing-install" 2>&1 || true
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

# Each link case seeds through the link, so the files reached through it must survive a refused cleanup.
expect_refused_through_link() {
  local name="$1" link="$2" target="$3" plugins="$4" repo="${5:-$fake_repo}" output ok=no
  mkdir -p "$target" "$(dirname "$link")"
  if ! ln -s "$target" "$link" 2>/dev/null || [[ ! -L "$link" ]]; then
    echo "SKIP $name (symbolic links are not available)"
    return
  fi
  seed "$plugins"
  output="$(run_deploy "$plugins" "$repo")"
  if grep -q "Refusing" <<<"$output" && outputs_present "$plugins"; then ok=yes; fi
  report "$name" "$ok" "$output"
}

touch_metadata() { mkdir -p "$1" && touch "$1/metadata_ros2_for_unity.xml"; }

touch_metadata "$work/f/Assets/Ros2ForUnity"
expect_refused_through_link "native directory is a symbolic link"   "$work/f/Assets/Ros2ForUnity/Plugins/Linux/x86_64" "$work/outside-f" "$work/f/Assets/Ros2ForUnity/Plugins"

touch_metadata "$work/g/Assets/Ros2ForUnity"
expect_refused_through_link "native platform parent is a symbolic link"   "$work/g/Assets/Ros2ForUnity/Plugins/Linux" "$work/outside-g" "$work/g/Assets/Ros2ForUnity/Plugins"

touch_metadata "$work/h/Assets/Ros2ForUnity"
expect_refused_through_link "shared StreamingAssets parent is a symbolic link"   "$work/h/Assets/StreamingAssets" "$work/outside-h" "$work/h/Assets/Ros2ForUnity/Plugins"

redirected_repo="$work/redirected-repo"
mkdir -p "$redirected_repo"
cp "$repo_root/deploy_unity_plugins.sh" "$redirected_repo/"
expect_refused_through_link "first build staging asset is a symbolic link"   "$redirected_repo/install/asset/Ros2ForUnity" "$work/outside-i/Ros2ForUnity"   "$redirected_repo/install/asset/Ros2ForUnity/Plugins" "$redirected_repo"

# An alias of the asset root would put the shared StreamingAssets target next to the alias, not the real asset.
alias_repo="$work/alias-repo"
mkdir -p "$alias_repo"
cp "$repo_root/deploy_unity_plugins.sh" "$alias_repo/"
expect_refused_through_link "asset root is an alias of the staging asset"   "$work/j/Ros2ForUnity" "$alias_repo/install/asset/Ros2ForUnity" "$work/j/Ros2ForUnity/Plugins" "$alias_repo"

touch_metadata "$work/k-real/Assets/Ros2ForUnity"
expect_refused_through_link "asset root is an alias of an asset with metadata"   "$work/k/Ros2ForUnity" "$work/k-real/Assets/Ros2ForUnity" "$work/k/Ros2ForUnity/Plugins"

# cd resolves ".." before the link by default, while rm resolves the link first. Through lnk/.., the staging
# path names the real staging asset for cd but an external asset without metadata for rm.
dotdot_repo="$work/dotdot-repo"
mkdir -p "$dotdot_repo/install/asset/Ros2ForUnity"
cp "$repo_root/deploy_unity_plugins.sh" "$dotdot_repo/"
expect_refused_through_link "staging path through a link and .. names an external asset"   "$dotdot_repo/lnk" "$work/dotdot-external/sub" "$dotdot_repo/lnk/../install/asset/Ros2ForUnity/Plugins" "$dotdot_repo"

if [[ "$failures" -ne 0 ]]; then
  echo "$failures cleanup guard test(s) failed" >&2
  exit 1
fi
echo "All cleanup guard tests passed"
