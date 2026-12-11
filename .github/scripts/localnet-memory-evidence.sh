#!/usr/bin/env bash
# Copyright 2026 Peaceful Studio OÜ
# SPDX-License-Identifier: Apache-2.0

set -uo pipefail

usage() {
  cat <<'USAGE'
Usage:
  localnet-memory-evidence.sh sample <out-dir> <interval-seconds> <max-seconds>
  localnet-memory-evidence.sh collect <out-dir>

sample   Appends `docker stats` memory for every container to docker-stats.tsv and the
         postgres server process count to postgres-processes.tsv. The time between samples
         is <interval-seconds> plus the time a sample takes. Stops by itself after
         <max-seconds>.
collect  Writes memory-cgroups.tsv (docker OOM flag, restart count, memory.max,
         memory.peak and memory.events per container), kernel-oom.log (kernel log lines
         about OOM kills) and kernel-log-status.txt (whether the kernel log was readable).
         Never fails the caller: a source it cannot read is recorded as such.
USAGE
}

postgres_container_ids() {
  timeout 30 docker ps -q --filter label=com.docker.compose.service=postgres
}

postgres_process_count() {
  local listing
  listing="$(timeout 30 docker top "$1" -eo pid,comm)" || return 1
  printf '%s\n' "${listing}" | awk 'NR > 1 && $2 == "postgres" { count++ } END { print count + 0 }'
}

sample() {
  local out="$1" interval="$2" max_seconds="$3" end timestamp id name count
  mkdir -p "${out}"
  end=$((SECONDS + max_seconds))
  while [ "${SECONDS}" -lt "${end}" ]; do
    timestamp="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
    timeout 30 docker stats --no-stream --format '{{.Name}}\t{{.MemUsage}}\t{{.MemPerc}}' 2>>"${out}/sampler-errors.log" |
      awk -v timestamp="${timestamp}" '{ print timestamp "\t" $0 }' >>"${out}/docker-stats.tsv" ||
      echo "${timestamp} docker stats failed" >>"${out}/sampler-errors.log"
    for id in $(postgres_container_ids 2>>"${out}/sampler-errors.log"); do
      name="$(timeout 30 docker inspect --format '{{.Name}}' "${id}" 2>>"${out}/sampler-errors.log")"
      count="$(postgres_process_count "${id}" 2>>"${out}/sampler-errors.log")" || count="unavailable"
      printf '%s\t%s\t%s\n' "${timestamp}" "${name#/}" "${count}" >>"${out}/postgres-processes.tsv"
    done
    sleep "${interval}"
  done
}

cgroup_directory() {
  find "${CGROUP_ROOT:-/sys/fs/cgroup}" -maxdepth 4 -type d \
    \( -name "docker-${1}.scope" -o -name "${1}" \) -print -quit 2>/dev/null
}

read_cgroup_file() {
  local file="$1/$2"
  if [ -r "${file}" ]; then tr '\n' ' ' <"${file}" | sed 's/ *$//'; else echo "unavailable"; fi
}

collect_cgroups() {
  local out="$1" id name docker_state directory
  printf 'container\tid\tdocker_oom_killed\tdocker_restart_count\tdocker_memory_limit\tcgroup_memory_max\tcgroup_memory_peak\tcgroup_memory_events\n' >"${out}/memory-cgroups.tsv"
  for id in $(timeout 30 docker ps -aq --no-trunc); do
    name="$(docker inspect --format '{{.Name}}' "${id}")"
    docker_state="$(docker inspect --format '{{.State.OOMKilled}}	{{.RestartCount}}	{{.HostConfig.Memory}}' "${id}")"
    directory="$(cgroup_directory "${id}")"
    if [ -n "${directory}" ]; then
      printf '%s\t%s\t%s\t%s\t%s\t%s\n' "${name#/}" "${id:0:12}" "${docker_state}" \
        "$(read_cgroup_file "${directory}" memory.max)" \
        "$(read_cgroup_file "${directory}" memory.peak)" \
        "$(read_cgroup_file "${directory}" memory.events)" >>"${out}/memory-cgroups.tsv"
    else
      printf '%s\t%s\t%s\tcgroup not found\tcgroup not found\tcgroup not found\n' "${name#/}" "${id:0:12}" "${docker_state}" >>"${out}/memory-cgroups.tsv"
    fi
  done
}

collect_kernel_log() {
  local out="$1" log
  if log="$({ sudo -n journalctl -k --no-pager || sudo -n dmesg --ctime; } 2>/dev/null)"; then
    printf '%s\n' "${log}" | grep -iE 'out of memory|oom-kill|oom_reaper|killed process' >"${out}/kernel-oom.log" || true
    echo "kernel log read: $(printf '%s\n' "${log}" | wc -l | tr -d ' ') lines scanned, $(wc -l <"${out}/kernel-oom.log" | tr -d ' ') matched" >"${out}/kernel-log-status.txt"
  else
    : >"${out}/kernel-oom.log"
    echo "kernel log unreadable: neither journalctl -k nor dmesg succeeded" >"${out}/kernel-log-status.txt"
  fi
}

collect() {
  local out="$1"
  mkdir -p "${out}"
  if docker info >/dev/null 2>&1; then
    collect_cgroups "${out}"
  else
    echo "docker unavailable: no container evidence collected" >"${out}/memory-cgroups.tsv"
  fi
  collect_kernel_log "${out}"
  cat "${out}/memory-cgroups.tsv" "${out}/kernel-log-status.txt"
}

case "${1:-}" in
  sample) [ "$#" -eq 4 ] || { usage >&2; exit 2; }; sample "$2" "$3" "$4" ;;
  collect) [ "$#" -eq 2 ] || { usage >&2; exit 2; }; collect "$2" ;;
  -h | --help) usage ;;
  *) usage >&2; exit 2 ;;
esac
