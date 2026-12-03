#!/usr/bin/env bash
# Copyright (c) 2026 Jianbin Liu.
#
# Regression tests for docker/check_native_closure.sh with real ELF libraries built by gcc.
# Each case lays out <work>/<case>/install/Plugins (the plugin directory) and <work>/<case>/build
# (a stand-in for the build workspace) and checks the script's exit status.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
check="$repo_root/docker/check_native_closure.sh"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
failures=0

new_case() {
  local root="$work/$1"
  mkdir -p "$root/install/Plugins" "$root/build"
  echo "int dep_value(void) { return 1; }" >"$root/dep.c"
  echo "int dep_value(void); int main_value(void) { return dep_value(); }" >"$root/main.c"
  echo "$root"
}

expect() {
  local name="$1" expected="$2" root="$3" status=0
  bash "$check" "$root/install/Plugins" "$root" "$root/ldd.log" >"$root/out.log" 2>&1 || status=$?
  if [ "$status" -eq "$expected" ]; then
    echo "PASS $name (exit $status)"
  else
    echo "FAIL $name: expected exit $expected, got $status"
    cat "$root/out.log"
    failures=$((failures + 1))
  fi
}

# Both libraries in the plugin directory, linked through $ORIGIN.
root=$(new_case closed)
gcc -shared -fPIC -Wl,-soname,libdep.so -o "$root/install/Plugins/libdep.so" "$root/dep.c"
gcc -shared -fPIC -o "$root/install/Plugins/libmain.so" "$root/main.c" \
  -L"$root/install/Plugins" -ldep -Wl,-rpath,'$ORIGIN'
expect "closure inside the plugin directory" 0 "$root"

# DT_NEEDED holds an absolute path into the build workspace (dependency linked by path, no SONAME).
root=$(new_case absolute-needed)
gcc -shared -fPIC -o "$root/build/libabs.so" "$root/dep.c"
gcc -shared -fPIC -o "$root/install/Plugins/libmain.so" "$root/main.c" "$root/build/libabs.so"
expect "absolute DT_NEEDED into the workspace" 1 "$root"

# RUNPATH leaves the plugin directory through "..": the unnormalized path starts with the plugin directory.
root=$(new_case runpath-dotdot)
gcc -shared -fPIC -Wl,-soname,librel.so -o "$root/build/librel.so" "$root/dep.c"
gcc -shared -fPIC -o "$root/install/Plugins/libmain.so" "$root/main.c" \
  -L"$root/build" -lrel -Wl,-rpath,'$ORIGIN/../../build'
expect "RUNPATH with .. into the workspace" 1 "$root"

# The dependency exists nowhere on the search path.
root=$(new_case unresolved)
gcc -shared -fPIC -Wl,-soname,libgone.so -o "$root/build/libgone.so" "$root/dep.c"
gcc -shared -fPIC -o "$root/install/Plugins/libmain.so" "$root/main.c" -L"$root/build" -lgone
expect "unresolved dependency" 1 "$root"

# Nothing to inspect is an inspection failure, not a pass.
root=$(new_case empty)
expect "empty plugin directory" 2 "$root"

# A file named like a shared library that ldd cannot read is an inspection failure.
root=$(new_case corrupt)
echo "not an ELF file" >"$root/install/Plugins/libcorrupt.so"
expect "corrupted shared library" 2 "$root"

if [ "$failures" -ne 0 ]; then
  echo "$failures native closure check case(s) failed."
  exit 1
fi
echo "All native closure check cases passed."
