#!/bin/bash
# Copyright (c) 2026 Jianbin Liu.
#
# Purpose:
# - Added a Docker CI-candidate smoke check for R2FU Linux artifact closure.
# - Sourced Jazzy setup with nounset temporarily disabled for upstream optional variables.
# - Derived the managed probe target framework from the installed .NET SDK.
# - Added an ldd closure check with only the plugin directory on the library search path
#   (docker/check_native_closure.sh).

set -euo pipefail

workspace="${1:-${R2FU_WORKDIR:-/workdir/ros2-for-unity}}"
asset_dir="$workspace/install/asset/Ros2ForUnity"
plugin_dir="$asset_dir/Plugins"
native_dir="$plugin_dir/Linux/x86_64"
ldd_log=$(mktemp "${TMPDIR:-/tmp}/r2fu-ci-smoke-ldd.XXXXXX")
topic_log=$(mktemp "${TMPDIR:-/tmp}/r2fu-ci-smoke-topic-list.XXXXXX")
isolated_ldd_log=$(mktemp "${TMPDIR:-/tmp}/r2fu-ci-smoke-isolated-ldd.XXXXXX")
managed_probe_dir=$(mktemp -d "${TMPDIR:-/tmp}/r2fu-managed-probe.XXXXXX")
cleanup() {
  local status=$?
  if [ "$status" -eq 0 ]; then
    rm -f "$ldd_log" "$isolated_ldd_log" "$topic_log"
    rm -rf "$managed_probe_dir"
  else
    echo "Keeping smoke diagnostic logs: $ldd_log $isolated_ldd_log $topic_log" >&2
    echo "Keeping managed probe directory: $managed_probe_dir" >&2
  fi
}
trap cleanup EXIT

# ros:jazzy setup scripts read optional variables without defaults under nounset.
set +u
source "/opt/ros/$ROS_DISTRO/setup.bash"
set -u

require_file() {
  local path="$1"
  if [ ! -f "$path" ]; then
    echo "Required file missing: $path" >&2
    exit 1
  fi
}

require_glob() {
  local pattern="$1"
  shopt -s nullglob
  local matches=( $pattern )
  shopt -u nullglob
  if [ "${#matches[@]}" -eq 0 ]; then
    echo "Required file pattern missing: $pattern" >&2
    exit 1
  fi
  echo "${matches[0]}"
}

require_test_artifact_absent() {
  if [[ -e "$1" || -L "$1" ]]; then
    echo "ABI test interface artifact was deployed at '$1'." >&2
    exit 1
  fi
}

check_abi_test_interface_artifacts() {
  local package=ros2cs_abi_test_interfaces
  local ros2cs_install_base="${R2FU_ROS2CS_INSTALL_BASE:-$workspace/src/ros2cs/install}"
  local ros2cs_build_base="${R2FU_ROS2CS_BUILD_BASE:-$workspace/src/ros2cs/build}"
  local fixture_manifest="$ros2cs_build_base/$package/install_manifest.txt"
  local streaming_dir="$workspace/install/asset/StreamingAssets/Ros2ForUnity"
  local file relative native_fixtures=0

  require_file "$ros2cs_install_base/lib/dotnet/${package}_assembly.dll"
  require_file "$fixture_manifest"
  require_test_artifact_absent "$plugin_dir/${package}_assembly.dll"
  require_test_artifact_absent "$native_dir/share/$package"
  require_test_artifact_absent "$streaming_dir/share/$package"
  while IFS= read -r file || [[ -n "$file" ]]; do
    [[ "$file" == "$ros2cs_install_base/"* ]] || continue
    relative="${file#"$ros2cs_install_base/"}"
    case "$relative" in
      lib/dotnet/"${package}_assembly."*)
        require_test_artifact_absent "$plugin_dir/${relative##*/}" ;;
      lib/*.so|lib/*.so.*|standalone/*.so|standalone/*.so.*|resources/*.so|resources/*.so.*)
        if [[ "${relative#*/}" != */* ]]; then
          require_file "$file"
          require_test_artifact_absent "$native_dir/${relative##*/}"
          native_fixtures=$((native_fixtures + 1))
        fi ;;
      share/ament_index/resource_index/*/"$package")
        require_test_artifact_absent "$native_dir/$relative"
        require_test_artifact_absent "$streaming_dir/$relative" ;;
    esac
  done < "$fixture_manifest"
  if [[ "$native_fixtures" -eq 0 ]]; then
    echo "No installed native ABI test interfaces were recorded in '$fixture_manifest'." >&2
    exit 1
  fi
  echo "ABI test interface assembly retained in the install tree and $native_fixtures native fixture entries excluded."
}

require_file "$plugin_dir/ros2cs_common.dll"
require_file "$plugin_dir/ros2cs_core.dll"

require_glob "$native_dir/librcl.so*" >/dev/null
require_glob "$native_dir/librmw_implementation.so*" >/dev/null
require_glob "$native_dir/libyaml*.so*" >/dev/null
check_abi_test_interface_artifacts

require_min_count() {
  local label="$1"
  local actual="$2"
  local minimum="$3"
  if ! [[ "$actual" =~ ^[0-9]+$ ]] || ! [[ "$minimum" =~ ^[0-9]+$ ]]; then
    echo "Invalid $label count check: actual='$actual' minimum='$minimum'" >&2
    exit 1
  fi
  if [ "$actual" -lt "$minimum" ]; then
    echo "$label count too low: $actual < $minimum" >&2
    exit 1
  fi
}

probe_managed_assemblies() {
  local dotnet_sdk_version
  local dotnet_sdk_major
  local target_framework

  dotnet_sdk_version=$(dotnet --version)
  dotnet_sdk_major=${dotnet_sdk_version%%.*}
  if ! [[ "$dotnet_sdk_major" =~ ^[0-9]+$ ]]; then
    echo "Could not determine the .NET SDK major version from '$dotnet_sdk_version'." >&2
    exit 1
  fi
  target_framework="net${dotnet_sdk_major}.0"
  echo "Managed assembly probe target framework: $target_framework (SDK $dotnet_sdk_version)"

  cat >"$managed_probe_dir/ManagedAssemblyProbe.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>$target_framework</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
</Project>
EOF
  cat >"$managed_probe_dir/Program.cs" <<'EOF'
using System.Reflection;
using System.Runtime.Loader;

if (args.Length == 0)
{
    Console.Error.WriteLine("No managed assemblies were provided.");
    return 2;
}

string pluginDir = Path.GetDirectoryName(Path.GetFullPath(args[0])) ?? Directory.GetCurrentDirectory();
AssemblyLoadContext.Default.Resolving += (context, name) =>
{
    string candidate = Path.Combine(pluginDir, name.Name + ".dll");
    return File.Exists(candidate) ? context.LoadFromAssemblyPath(candidate) : null;
};

foreach (string assemblyPath in args)
{
    string fullPath = Path.GetFullPath(assemblyPath);
    Assembly assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(fullPath);
    Console.WriteLine("Loaded managed assembly: " + assembly.GetName().Name);
    foreach (AssemblyName reference in assembly.GetReferencedAssemblies())
    {
        AssemblyLoadContext.Default.LoadFromAssemblyName(reference);
    }
}

return 0;
EOF
  dotnet run --project "$managed_probe_dir" -- \
    "$plugin_dir/ros2cs_common.dll" \
    "$plugin_dir/ros2cs_core.dll"
}

managed_count=$(find "$plugin_dir" -maxdepth 1 -type f | wc -l)
native_count=$(find "$native_dir" -maxdepth 1 -type f | wc -l)
# Defaults match the expected Jazzy standalone artifact shape; override only when the package layout changes.
min_managed_count=${R2FU_DOCKER_MIN_MANAGED_FILES:-10}
min_native_count=${R2FU_DOCKER_MIN_NATIVE_FILES:-20}
ros_cli_timeout=${R2FU_DOCKER_ROS_CLI_TIMEOUT:-30s}
require_min_count "managed artifact" "$managed_count" "$min_managed_count"
require_min_count "native artifact" "$native_count" "$min_native_count"

echo "Checking managed assembly loadability."
probe_managed_assemblies

echo "Checking native dependency closure with ldd."
find "$native_dir" -maxdepth 1 -type f -name "*.so*" -print0 |
  sort -z |
  while IFS= read -r -d '' native_lib; do
    echo "==> $native_lib"
    ldd "$native_lib"
  done | tee "$ldd_log"
if grep -q "not found" "$ldd_log"; then
  echo "Native dependency closure has unresolved libraries." >&2
  echo "ldd log: $ldd_log" >&2
  exit 1
fi

echo "Checking native dependency closure without the ROS underlay."
# The check above runs with /opt/ros sourced, so a library missing from the plugin directory can still
# resolve there. r2fu-check-native-closure puts only the plugin directory on the search path and
# normalizes every resolved path: dependencies must resolve into it or into the base system.
closure_check=$(command -v r2fu-check-native-closure || echo "$(dirname "${BASH_SOURCE[0]}")/check_native_closure.sh")
"$closure_check" "$native_dir" "$workspace" "$isolated_ldd_log"

echo "Checking ROS 2 CLI context availability."
# 30 s covers Fast DDS loopback discovery on cold CI runners; increase with R2FU_DOCKER_ROS_CLI_TIMEOUT if needed.
timeout "$ros_cli_timeout" ros2 topic list >"$topic_log"

# Linux artifact closure for the image's ROS distro only. This does not validate Windows artifacts or Unity Editor/Player behavior.
echo "R2FU_DOCKER_CI_SMOKE_PASS distro=${ROS_DISTRO:-unset} platform=linux managed=$managed_count native=$native_count rmw=${RMW_IMPLEMENTATION:-unset} ldd_log=$ldd_log topic_log=$topic_log"
