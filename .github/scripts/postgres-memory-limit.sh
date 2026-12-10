#!/usr/bin/env bash
# Copyright 2026 Peaceful Studio OÜ
# SPDX-License-Identifier: Apache-2.0

set -euo pipefail

usage() {
  cat <<'USAGE'
Usage:
  postgres-memory-limit.sh raise <resource-constraints.yaml> <size>
  postgres-memory-limit.sh verify <size>

raise   Sets the postgres service's mem_limit in the compose resource constraints file
        to <size>. Fails if the file has no single postgres mem_limit to change. Leaves
        a limit that is already >= <size> alone.
verify  Fails unless every running compose postgres container has a memory limit >= <size>.

<size> is a number with an optional b, k, m or g unit (2g, 4gb, 512mb).
USAGE
}

to_bytes() {
  local value="${1,,}" multiplier
  [[ "${value}" =~ ^([0-9]+)([bkmg]?)b?$ ]] || return 1
  case "${BASH_REMATCH[2]}" in
    '' | b) multiplier=1 ;;
    k) multiplier=1024 ;;
    m) multiplier=$((1024 * 1024)) ;;
    g) multiplier=$((1024 * 1024 * 1024)) ;;
  esac
  echo $((BASH_REMATCH[1] * multiplier))
}

postgres_limit_lines() {
  awk '
    /^[^[:space:]#]/ { in_services = ($0 ~ /^services:[[:space:]]*$/); in_postgres = 0; next }
    in_services && /^  [A-Za-z0-9_.-]+:[[:space:]]*$/ { in_postgres = ($1 == "postgres:"); next }
    in_services && in_postgres && /^    mem_limit:/ {
      value = $2
      gsub(/["\047]/, "", value)
      print NR "\t" value
    }
  ' "$1"
}

single_postgres_limit() {
  local file="$1" lines count
  lines="$(postgres_limit_lines "${file}")"
  count="$(printf '%s' "${lines}" | grep -c . || true)"
  [ "${count}" -eq 1 ] || {
    echo "::error::expected exactly one postgres mem_limit in ${file}, found ${count}" >&2
    return 1
  }
  printf '%s\n' "${lines}"
}

raise() {
  local file="$1" wanted="$2" wanted_bytes line current current_bytes
  [ -f "${file}" ] || { echo "::error::${file} not found" >&2; return 1; }
  wanted_bytes="$(to_bytes "${wanted}")" || { echo "::error::cannot read size '${wanted}'" >&2; return 1; }
  IFS=$'\t' read -r line current <<<"$(single_postgres_limit "${file}")" || return 1
  current_bytes="$(to_bytes "${current}")" || { echo "::error::cannot read postgres mem_limit '${current}' in ${file}" >&2; return 1; }
  if [ "${current_bytes}" -ge "${wanted_bytes}" ]; then
    echo "postgres mem_limit is already ${current} (>= ${wanted}); leaving ${file} as is"
    return 0
  fi
  awk -v line="${line}" -v wanted="${wanted}" \
    'NR == line { sub(/mem_limit:[[:space:]]*[^[:space:]#]+/, "mem_limit: " wanted) } { print }' \
    "${file}" >"${file}.raised"
  mv "${file}.raised" "${file}"
  IFS=$'\t' read -r line current <<<"$(single_postgres_limit "${file}")" || return 1
  [ "$(to_bytes "${current}")" -eq "${wanted_bytes}" ] || {
    echo "::error::postgres mem_limit reads '${current}' after raising it to ${wanted}" >&2
    return 1
  }
  echo "postgres mem_limit raised to ${current} in ${file}"
  awk '/^    mem_limit:/ { print $2 }' "${file}" | while read -r limit; do to_bytes "${limit}"; done |
    LC_ALL=C awk '{ total += $1 } END { printf "sum of every mem_limit in the file: %.2f GiB\n", total / 1073741824 }'
}

verify() {
  local wanted="$1" wanted_bytes ids id actual
  wanted_bytes="$(to_bytes "${wanted}")" || { echo "::error::cannot read size '${wanted}'" >&2; return 1; }
  ids="$(docker ps -q --filter label=com.docker.compose.service=postgres)"
  [ -n "${ids}" ] || { echo "::error::no running compose postgres container found" >&2; return 1; }
  for id in ${ids}; do
    actual="$(docker inspect --format '{{.HostConfig.Memory}}' "${id}")"
    if [ "${actual}" -lt "${wanted_bytes}" ] || [ "${actual}" -eq 0 ]; then
      echo "::error::postgres container ${id} has memory limit ${actual} bytes, expected at least ${wanted_bytes} (${wanted})" >&2
      return 1
    fi
    echo "postgres container ${id} runs with memory limit ${actual} bytes (>= ${wanted})"
  done
}

case "${1:-}" in
  raise) [ "$#" -eq 3 ] || { usage >&2; exit 2; }; raise "$2" "$3" ;;
  verify) [ "$#" -eq 2 ] || { usage >&2; exit 2; }; verify "$2" ;;
  -h | --help) usage ;;
  *) usage >&2; exit 2 ;;
esac
