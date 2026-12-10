#!/usr/bin/env bash
# Copyright (c) 2026 Jianbin Liu.
#
# Regression tests for the temporary Unity project used by create_unity_package.sh.
# A fake Unity executable records the project paths it is asked to create and open,
# so no Unity installation or licence is needed.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
unity_version="6000.0.1f1"
fake_unity="$work/editors/$unity_version/Editor/Unity"
unity_log="$work/unity.log"
package_log="$work/package.log"
package_file="Ros2ForUnity_jazzy_linux_x86_64.unitypackage"
failures=0

mkdir -p "$(dirname "$fake_unity")" "$work/asset/Ros2ForUnity/Plugins"
touch "$work/asset/Ros2ForUnity/Plugins/plugin.txt"
cat > "$fake_unity" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
case "$1" in
  -createProject)
    mkdir -p "$2/ProjectSettings" "$2/Assets"
    echo "create $2" >> "$FAKE_UNITY_LOG"
    echo "fake Unity create $FAKE_UNITY_SCENARIO"
    if [[ "$FAKE_UNITY_SCENARIO" == "create-failure" ]]; then
      exit 1
    fi
    echo "m_EditorVersion: 6000.0.1f1" > "$2/ProjectSettings/ProjectVersion.txt"
    ;;
  -projectPath)
    project="$2"
    output="$5"
    parent="$(dirname "$project")"
    echo "export $project mode=$(stat -c %a "$parent") owner=$(stat -c %u "$parent")" >> "$FAKE_UNITY_LOG"
    if [ -e "$project/Packages/attacker.json" ]; then
      echo "opened a project with foreign Packages" >> "$FAKE_UNITY_LOG"
    fi
    echo "fake Unity export $FAKE_UNITY_SCENARIO"
    case "$FAKE_UNITY_SCENARIO" in
      export-failure) exit 1 ;;
      missing-package) ;;
      empty-package) : > "$output" ;;
      *) tar -cf "$output" -C "$project" Assets ;;
    esac
    ;;
  *)
    echo "unexpected arguments: $*" >&2
    exit 2
    ;;
esac
EOF
chmod +x "$fake_unity"

run_package() {
  local tmp_root="$1" output_dir="$2"
  : > "$unity_log"
  TMPDIR="$tmp_root" FAKE_UNITY_LOG="$unity_log" FAKE_UNITY_SCENARIO="${3:-success}" \
    bash "$repo_root/create_unity_package.sh" -u "$fake_unity" -i "$work/asset/Ros2ForUnity" \
    -o "$output_dir" --distro jazzy >"$package_log" 2>&1
}

exported_project() {
  sed -n 's/^export \(.*\) mode=[0-9]* owner=[0-9]*$/\1/p' "$unity_log"
}

report() {
  local name="$1" ok="$2"
  if [[ "$ok" == "yes" ]]; then
    echo "PASS $name"
  else
    echo "FAIL $name"
    sed 's/^/  /' "$unity_log" "$package_log"
    failures=$((failures + 1))
  fi
}

# A pre-created project at the old predictable path must be neither opened nor modified.
tmp_root="$work/tmp-precreated"
legacy="$tmp_root/ros2cs_unity_project/$unity_version"
mkdir -p "$legacy/ProjectSettings" "$legacy/Packages" "$legacy/Assets"
echo "m_EditorVersion: $unity_version" > "$legacy/ProjectSettings/ProjectVersion.txt"
echo '{}' > "$legacy/Packages/attacker.json"
touch "$legacy/Assets/keep.txt"
ok=no
if run_package "$tmp_root" "$work/out1"; then
  project="$(exported_project)"
  if [[ -n "$project" && "$project" != "$legacy" && -f "$legacy/Assets/keep.txt" &&
        ! -e "$legacy/Assets/Ros2ForUnity" ]] && ! grep -q "foreign Packages" "$unity_log"; then
    ok=yes
  fi
fi
report "pre-created predictable project is ignored" "$ok"

# A symlink at the old path must not redirect the Assets cleanup into another project.
tmp_root="$work/tmp-symlink"
victim="$work/victim-project"
mkdir -p "$victim/ProjectSettings" "$victim/Assets" "$tmp_root/ros2cs_unity_project"
echo "m_EditorVersion: $unity_version" > "$victim/ProjectSettings/ProjectVersion.txt"
touch "$victim/Assets/keep.txt"
ln -s "$victim" "$tmp_root/ros2cs_unity_project/$unity_version"
ok=no
if run_package "$tmp_root" "$work/out2" && [[ -f "$victim/Assets/keep.txt" ]] &&
   [[ "$(exported_project)" != "$tmp_root/ros2cs_unity_project/$unity_version" ]]; then
  ok=yes
fi
report "symlink at the predictable path is not followed" "$ok"

for scenario in create-failure export-failure missing-package empty-package; do
  tmp_root="$work/tmp-$scenario"
  output_dir="$work/out-$scenario"
  stage=export
  case "$scenario" in
    create-failure)
      stage=create
      expected_error="Unity project creation failed"
      ;;
    export-failure) expected_error="Unity package export failed" ;;
    missing-package) expected_error="output package was not created" ;;
    empty-package) expected_error="Unity output package is empty" ;;
  esac

  ok=no
  if ! run_package "$tmp_root" "$output_dir" "$scenario"; then
    project="$(sed -n 's/^create //p' "$unity_log")"
    if [[ -n "$project" && -d "$project/Assets" && ! -e "$output_dir/$package_file.sha256.txt" ]] &&
       grep -Fq "$expected_error" "$package_log" &&
       grep -Fxq "fake Unity $stage $scenario" "$tmp_root"/ros2cs_unity_project_logs.*/"${stage}_$unity_version.log"; then
      ok=yes
    fi
  fi
  report "$scenario preserves the project and Unity log" "$ok"
done

verify_private_export() {
  local project="$1" output_dir="$2"
  [[ -n "$project" && ! -e "$(dirname "$project")" ]] &&
    grep -Fxq "export $project mode=700 owner=$(id -u)" "$unity_log" &&
    (cd "$output_dir" && [[ -s "$package_file" ]] && sha256sum --strict -c "$package_file.sha256.txt")
}

# Each run uses its own owner-only directory and removes it after a successful export.
tmp_root="$work/tmp-fresh"
output_dir="$work/out3"
mkdir -p "$tmp_root"
ok=no
if run_package "$tmp_root" "$output_dir"; then
  first="$(exported_project)"
  if verify_private_export "$first" "$output_dir" && run_package "$tmp_root" "$output_dir"; then
    second="$(exported_project)"
    if [[ "$(dirname "$first")" != "$(dirname "$second")" ]] && verify_private_export "$second" "$output_dir"; then
      ok=yes
    fi
  fi
fi
report "each run uses a fresh private project and removes it" "$ok"

if [[ "$failures" -ne 0 ]]; then
  echo "$failures create_unity_package temporary project test(s) failed" >&2
  exit 1
fi
echo "All create_unity_package temporary project tests passed"
