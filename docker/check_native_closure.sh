#!/usr/bin/env bash
# Copyright (c) 2026 Jianbin Liu.
#
# Checks the Linux native plugin closure without the ROS underlay: ldd runs with only the plugin
# directory on the library search path, and every resolved dependency path is normalized before it
# is classified, so absolute DT_NEEDED entries and RUNPATH entries with ".." cannot escape the check.
#
# Usage: check_native_closure.sh <native_dir> <workspace> [ldd_log]
# Exit status: 0 closed; 1 a dependency is unresolved or resolves into /opt or the workspace;
# 2 the inspection itself failed.
set -uo pipefail

if [ "$#" -lt 2 ]; then
  echo "Usage: $0 <native_dir> <workspace> [ldd_log]" >&2
  exit 2
fi
native_dir=$(realpath -e -- "$1") || exit 2
workspace=$(realpath -m -- "$2") || exit 2
log="${3:-$(mktemp "${TMPDIR:-/tmp}/r2fu-native-closure-ldd.XXXXXX")}"

if ! find "$native_dir" -maxdepth 1 -type f -name '*.so*' -print0 |
  sort -z |
  while IFS= read -r -d '' lib; do
    echo "==> $lib"
    env -i PATH=/usr/bin:/bin LD_LIBRARY_PATH="$native_dir" ldd "$lib" ||
      { echo "ldd failed for $lib" >&2; exit 2; }
  done >"$log"; then
  echo "Native closure inspection failed in $native_dir; ldd log: $log" >&2
  exit 2
fi
if ! grep -q '^==> ' "$log"; then
  echo "No native libraries were inspected in $native_dir." >&2
  exit 2
fi
echo "Inspected $(grep -c '^==> ' "$log") native libraries without the ROS underlay."

# Every resolved dependency as "<library><TAB><path>": "name => /path (addr)" lines and absolute
# DT_NEEDED or loader lines "/path (addr)".
deps=$(awk '
  /^==> / { lib = substr($0, 5); next }
  $2 == "=>" && substr($3, 1, 1) == "/" { print lib "\t" $3; next }
  substr($1, 1, 1) == "/" { print lib "\t" $1 }
' "$log") || exit 2
unresolved=$(awk '
  /^==> / { lib = substr($0, 5); next }
  /not found/ { print lib ": " $1 }
' "$log" | sort -u) || exit 2

leaked=""
system_libs=""
if [ -n "$deps" ]; then
  # Normalize each distinct path once, then classify every dependency in one awk pass.
  mapfile -t paths < <(printf '%s\n' "$deps" | cut -f2 | sort -u)
  mapfile -t real_paths < <(realpath -m -- "${paths[@]}") || exit 2
  if [ "${#paths[@]}" -ne "${#real_paths[@]}" ]; then
    echo "Path normalization returned ${#real_paths[@]} entries for ${#paths[@]} paths." >&2
    exit 2
  fi
  classified=$(awk -F'\t' -v native="$native_dir/" -v workspace="$workspace/" '
    FNR == NR { real[$1] = $2; next }
    {
      resolved = real[$2]
      if (index(resolved, native) == 1) next
      if (index(resolved, "/opt/") == 1 || index(resolved, workspace) == 1) print "leak\t" $1 ": " $2 " -> " resolved
      else print "system\t" resolved
    }
  ' <(paste <(printf '%s\n' "${paths[@]}") <(printf '%s\n' "${real_paths[@]}")) <(printf '%s\n' "$deps")) || exit 2
  leaked=$(printf '%s\n' "$classified" | awk -F'\t' '$1 == "leak" { print $2 }' | sort -u)
  system_libs=$(printf '%s\n' "$classified" | awk -F'\t' '$1 == "system" { print $2 }' | sort -u)
fi

status=0
if [ -n "$unresolved" ]; then
  echo "Unresolved native dependencies without the ROS underlay:" >&2
  echo "$unresolved" >&2
  status=1
fi
if [ -n "$leaked" ]; then
  echo "Native dependencies resolve outside the plugin directory, into /opt or the workspace:" >&2
  echo "$leaked" >&2
  status=1
fi
if [ "$status" -ne 0 ]; then
  echo "ldd log: $log" >&2
  exit "$status"
fi
echo "Base-system libraries resolved outside the plugin directory:" \
  $(printf '%s\n' "$system_libs" | xargs -r -n1 basename)
