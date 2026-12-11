#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

fake_repo="$work/repo"
install="$work/install"
asset="$fake_repo/install/asset/Ros2ForUnity"
plugins="$asset/Plugins"
native="$plugins/Linux/x86_64"
streaming_share="$fake_repo/install/asset/StreamingAssets/Ros2ForUnity/share"
package=ros2cs_abi_test_interfaces
neighbor="${package}_extra"

managed_excluded=("${package}_assembly.dll" "${package}_assembly.deps.json" "${package}_assembly.runtimeconfig.json")
managed_kept=(ros2cs_common.dll ros2cs_core.dll test_msgs_assembly.dll test_msgs_assembly.deps.json "${neighbor}_assembly.dll")
native_excluded=(
  "lib${package}__rosidl_generator_c.so"
  "lib${package}__rosidl_typesupport_fastrtps_cpp.so.1"
  "lib${package}_width_probe__rosidl_typesupport_c_native.so"
  "lib${package}_ab2_d__rosidl_typesupport_c_native.so"
  "lib${package}_srv_width_service__rosidl_typesupport_introspection_c_native.so"
)
native_kept=(
  libtest_msgs__rosidl_generator_c.so
  libtest_msgs_basic_types__rosidl_typesupport_c_native.so
  "lib${neighbor}__rosidl_generator_c.so"
  "lib${package}_other_msg__rosidl_typesupport_c_native.so"
)
index=ament_index/resource_index

mkdir -p "$plugins" "$fake_repo/src/Ros2ForUnity" "$install/lib/dotnet" \
  "$install/standalone" "$install/resources" "$install/share/$package" \
  "$install/share/$index"/{packages,rosidl_interfaces,rmw_typesupport}
cp "$repo_root/deploy_unity_plugins.sh" "$fake_repo/"
touch "$fake_repo/src/Ros2ForUnity/metadata_ros2cs.xml"

for file in "${managed_excluded[@]}" "${managed_kept[@]}"; do
  touch "$install/lib/dotnet/$file"
done
for file in "${native_excluded[@]}" "${native_kept[@]}"; do
  touch "$install/lib/$file"
done
touch "$install/standalone/${native_excluded[0]}" "$install/resources/${native_excluded[2]}"
touch "$install/standalone"/{librcl.so,libclass_loader.so,libfastrtps.so,librmw_implementation.so,librcl_logging_noop.so,libyaml.so}
touch "$install/share/$package/package.xml" "$install/share/$index/packages/$package" \
  "$install/share/$index/packages/rmw_implementation" "$install/share/$index/rmw_typesupport/rmw_fastrtps_cpp"
printf 'msg/WidthProbe.idl\nmsg/AB2D.idl\nsrv/WidthService.idl\n' > "$install/share/$index/rosidl_interfaces/$package"
touch "$plugins/${package}_assembly.deps.json"

env -u AMENT_PREFIX_PATH -u CMAKE_PREFIX_PATH -u ROS_DISTRO -u LD_LIBRARY_PATH ROS2_ROOT="$install" \
  "$fake_repo/deploy_unity_plugins.sh" "$plugins" "$install"

failed=0
assert_absent() {
  if [[ -e "$1" || -L "$1" ]]; then
    echo "FAIL test-only package file was deployed: $1" >&2
    failed=1
  fi
}
assert_file() {
  if [[ ! -f "$1" ]]; then
    echo "FAIL expected file is missing: $1" >&2
    failed=1
  fi
}

for file in "${managed_excluded[@]}"; do
  assert_absent "$plugins/$file"
  assert_file "$install/lib/dotnet/$file"
done
for file in "${native_excluded[@]}"; do
  assert_absent "$native/$file"
  assert_file "$install/lib/$file"
done
for file in "${managed_kept[@]}"; do
  assert_file "$plugins/$file"
done
for file in "${native_kept[@]}"; do
  assert_file "$native/$file"
done
for share in "$native/share" "$streaming_share"; do
  assert_absent "$share/$package"
  assert_absent "$share/$index/packages/$package"
  assert_absent "$share/$index/rosidl_interfaces/$package"
  assert_file "$share/$index/packages/rmw_implementation"
done
assert_file "$install/share/$package/package.xml"
assert_file "$install/share/$index/packages/$package"
assert_file "$install/share/$index/rosidl_interfaces/$package"

orphan="$work/orphan"
mkdir -p "$orphan/lib/dotnet"
touch "$orphan/lib/dotnet/"{ros2cs_common.dll,ros2cs_core.dll,test_msgs_assembly.dll}
orphan_shim="lib${package}_srv_width_service__rosidl_typesupport_c_native.so.1"
neighbor_shim="lib${package}_other_msg__rosidl_typesupport_c_native.so"
touch "$orphan/lib/$orphan_shim" "$orphan/lib/$neighbor_shim"
if env -u AMENT_PREFIX_PATH -u CMAKE_PREFIX_PATH -u ROS_DISTRO -u LD_LIBRARY_PATH ROS2_ROOT="$install" \
  "$fake_repo/deploy_unity_plugins.sh" "$plugins" "$orphan" >"$work/orphan.log" 2>&1; then
  echo "FAIL deployment accepted an orphan ABI shim without an interface index" >&2
  failed=1
elif ! grep -Fq 'without a usable ROSIDL index' "$work/orphan.log"; then
  cat "$work/orphan.log" >&2
  failed=1
fi
assert_file "$orphan/lib/$orphan_shim"
assert_file "$plugins/test_msgs_assembly.dll"
assert_file "$native/libtest_msgs__rosidl_generator_c.so"

rm -- "$orphan/lib/$orphan_shim"
env -u AMENT_PREFIX_PATH -u CMAKE_PREFIX_PATH -u ROS_DISTRO -u LD_LIBRARY_PATH ROS2_ROOT="$install" \
  "$fake_repo/deploy_unity_plugins.sh" "$plugins" "$orphan"
assert_file "$native/$neighbor_shim"
assert_file "$plugins/test_msgs_assembly.dll"

if [[ "$failed" -ne 0 ]]; then
  exit 1
fi
echo "PASS ABI fixture deployment exclusion and missing-index guard"
