#!/usr/bin/env bash
set -euo pipefail
release_zip="${1:?release ZIP is required}"
source_checkout="${2:-}"
host_root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
asset_root="$host_root/Assets/Ros2ForUnity"
temp_root="$host_root/.asset-extract"
rm -rf "$temp_root" "$asset_root"
mkdir -p "$temp_root" "$host_root/Assets"
unzip -q "$release_zip" -d "$temp_root"
asset_source="$(find "$temp_root" -type d -name Ros2ForUnity -print -quit)"
test -n "$asset_source"
cp -a "$asset_source" "$asset_root"
if [[ -n "$source_checkout" ]]; then
  rm -rf "$asset_root/Scripts"
  cp -a "$source_checkout/src/Ros2ForUnity/Scripts" "$asset_root/Scripts"
fi
# Test assemblies cannot reference Assembly-CSharp, so the host compiles the asset into its own assembly.
printf '{ "name": "Ros2ForUnity", "autoReferenced": true }\n' > "$asset_root/Ros2ForUnity.asmdef"
sha="$(sha256sum "$release_zip" | awk '{print $1}')"
commit="unknown"
dirty="null"
if [[ -n "$source_checkout" ]]; then
  commit="$(git -C "$source_checkout" rev-parse HEAD)"
  if [[ -n "$(git -C "$source_checkout" status --porcelain -- src/Ros2ForUnity/Scripts)" ]]; then dirty="true"; else dirty="false"; fi
fi
json_escape() {
  local value="${1//\\/\\\\}"
  value="${value//\"/\\\"}"
  value="${value//$'\t'/\\t}"
  value="${value//$'\n'/\\n}"
  printf '%s' "${value//$'\r'/\\r}"
}
printf '{"zip":"%s","zipSha256":"%s","r2fuCommit":"%s","r2fuScriptsDirty":%s}\n' \
  "$(json_escape "$release_zip")" "$sha" "$commit" "$dirty" > "$host_root/test-input.json"
rm -rf "$temp_root"
