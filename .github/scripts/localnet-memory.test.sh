#!/usr/bin/env bash
# Copyright 2026 Peaceful Studio OÜ
# SPDX-License-Identifier: Apache-2.0

set -uo pipefail

usage() {
  cat <<'USAGE'
Usage: localnet-memory.test.sh

Regression test for postgres-memory-limit.sh and localnet-memory-evidence.sh, run in a
mktemp root with a stub docker and sudo on PATH. Asserts that raise changes only the
postgres mem_limit, leaves a limit that is already high alone, and fails loudly on a
missing postgres limit; that verify rejects a container below the limit; that sample stops
by itself; and that collect records cgroup files and kernel OOM lines.

Exits non-zero on any assertion failure.
USAGE
}

case "${1:-}" in
  -h | --help)
    usage
    exit 0
    ;;
esac

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
limit_script="${script_dir}/postgres-memory-limit.sh"
evidence_script="${script_dir}/localnet-memory-evidence.sh"

work_dir="$(mktemp -d)"
trap 'rm -rf "${work_dir}"' EXIT

failures=0
pass() { echo "  ok: $1"; }
fail() {
  echo "  FAIL: $1" >&2
  failures=$((failures + 1))
}

expect_status() {
  local description="$1" expected="$2" status=0
  shift 2
  "$@" >"${work_dir}/last.out" 2>&1 || status=$?
  if [ "${status}" -eq "${expected}" ]; then pass "${description}"; else
    fail "${description} (exit ${status}, wanted ${expected})"
    cat "${work_dir}/last.out" >&2
  fi
}

expect_file_contains() {
  if grep -qF -- "$2" "$1"; then pass "$3"; else
    fail "$3"
    cat "$1" >&2
  fi
}

constraints() {
  cat <<YAML
## header comment
services:
  nginx:
    mem_limit: 32mb
  postgres:
    mem_limit: $1
  canton:
    mem_limit: 2g
    environment:
      _JAVA_OPTIONS: "-Xmx1g"
YAML
}

constraints 2g >"${work_dir}/two.yaml"
expect_status "raise 2g to 4g succeeds" 0 "${limit_script}" raise "${work_dir}/two.yaml" 4g
constraints 4g >"${work_dir}/expected.yaml"
if diff -q "${work_dir}/two.yaml" "${work_dir}/expected.yaml" >/dev/null; then
  pass "only the postgres limit changed"
else
  fail "only the postgres limit changed"
  diff "${work_dir}/expected.yaml" "${work_dir}/two.yaml" >&2
fi

for already in 4g 8g 4096mb; do
  constraints "${already}" >"${work_dir}/high.yaml"
  cp "${work_dir}/high.yaml" "${work_dir}/high.before"
  expect_status "raise leaves ${already} alone" 0 "${limit_script}" raise "${work_dir}/high.yaml" 4g
  if diff -q "${work_dir}/high.yaml" "${work_dir}/high.before" >/dev/null; then pass "${already} file untouched"; else fail "${already} file untouched"; fi
done

for other in 3.5g '"5g"' 1t; do
  printf 'services:\n  postgres:\n    mem_limit: 2g\n  canton:\n    mem_limit: %s\n' "${other}" >"${work_dir}/other.yaml"
  expect_status "raise ignores an unparseable limit on another service (${other})" 0 "${limit_script}" raise "${work_dir}/other.yaml" 4g
  expect_file_contains "${work_dir}/last.out" "postgres mem_limit raised to 4g" "raise still reports the postgres change (${other})"
  printf 'services:\n  postgres:\n    mem_limit: 4g\n  canton:\n    mem_limit: %s\n' "${other}" >"${work_dir}/other.expected"
  if diff -q "${work_dir}/other.yaml" "${work_dir}/other.expected" >/dev/null; then pass "only the postgres line changed (${other})"; else fail "only the postgres line changed (${other})"; fi
done

printf 'services:\n  nginx:\n    mem_limit: 32mb\n' >"${work_dir}/none.yaml"
expect_status "raise fails when postgres has no limit" 1 "${limit_script}" raise "${work_dir}/none.yaml" 4g
expect_file_contains "${work_dir}/last.out" "found 0" "the failure names what was not found"
printf 'services:\n  postgres:\n    mem_limit: lots\n' >"${work_dir}/odd.yaml"
expect_status "raise fails on an unreadable limit" 1 "${limit_script}" raise "${work_dir}/odd.yaml" 4g
expect_status "raise fails on a missing file" 1 "${limit_script}" raise "${work_dir}/absent.yaml" 4g

stub_bin="${work_dir}/bin"
mkdir -p "${stub_bin}"
cat >"${stub_bin}/docker" <<'STUB'
#!/usr/bin/env bash
case "$1" in
  info) exit 0 ;;
  ps)
    case "$*" in
      *label=*) echo pgid ;;
      *) printf 'pgid\notherid\n' ;;
    esac
    ;;
  stats) printf 'postgres\t100MiB / 2GiB\t4.88%%\n' ;;
  top)
    if [ -n "${STUB_TOP_FAILS:-}" ] || [[ "$*" != *pid* ]]; then
      echo "Error response from daemon: Couldn't find PID field in ps output" >&2
      exit 1
    fi
    printf 'PID COMMAND\n1 postgres\n40 postgres\n41 sh\n'
    ;;
  inspect)
    case "$*" in
      *State.OOMKilled*) printf 'false\t0\t4294967296\n' ;;
      *.HostConfig.Memory*) echo "${STUB_POSTGRES_LIMIT:-4294967296}" ;;
      *.Name*) if [[ "$*" == *pgid ]]; then echo /postgres; else echo /canton; fi ;;
    esac
    ;;
esac
STUB
cat >"${stub_bin}/sudo" <<'STUB'
#!/usr/bin/env bash
shift
printf 'boot line\nMemory cgroup out of memory: Killed process 248 (postgres)\nother line\n'
STUB
cat >"${stub_bin}/timeout" <<'STUB'
#!/usr/bin/env bash
shift
exec "$@"
STUB
chmod +x "${stub_bin}/docker" "${stub_bin}/sudo" "${stub_bin}/timeout"
stubbed() { env PATH="${stub_bin}:${PATH}" "$@"; }

expect_status "verify accepts a 4g container" 0 stubbed "${limit_script}" verify 4g
expect_status "verify rejects a 2g container" 1 stubbed STUB_POSTGRES_LIMIT=2147483648 "${limit_script}" verify 4g
expect_status "verify rejects an unlimited container" 1 stubbed STUB_POSTGRES_LIMIT=0 "${limit_script}" verify 4g

started=$SECONDS
expect_status "sample stops by itself" 0 stubbed "${evidence_script}" sample "${work_dir}/evidence" 1 2
if [ $((SECONDS - started)) -le 6 ]; then pass "sample stayed within its bound"; else fail "sample stayed within its bound"; fi
expect_file_contains "${work_dir}/evidence/docker-stats.tsv" "postgres	100MiB / 2GiB" "sample records docker stats"
expect_file_contains "${work_dir}/evidence/postgres-processes.tsv" "postgres	2" "sample counts postgres server processes"

expect_status "sample survives a process count that cannot be taken" 0 stubbed STUB_TOP_FAILS=1 "${evidence_script}" sample "${work_dir}/uncounted" 1 1
expect_file_contains "${work_dir}/uncounted/postgres-processes.tsv" "postgres	unavailable" "an uncountable process count is marked unavailable, not 0"
if grep -q "	0$" "${work_dir}/uncounted/postgres-processes.tsv"; then fail "no uncountable row is written as 0"; else pass "no uncountable row is written as 0"; fi

mkdir -p "${work_dir}/cgroup/system.slice/docker-pgid.scope"
printf '4294967296\n' >"${work_dir}/cgroup/system.slice/docker-pgid.scope/memory.max"
printf '3000000000\n' >"${work_dir}/cgroup/system.slice/docker-pgid.scope/memory.peak"
printf 'low 0\nhigh 0\nmax 12\noom 3\noom_kill 1\n' >"${work_dir}/cgroup/system.slice/docker-pgid.scope/memory.events"
expect_status "collect succeeds" 0 stubbed CGROUP_ROOT="${work_dir}/cgroup" "${evidence_script}" collect "${work_dir}/collected"
expect_file_contains "${work_dir}/collected/memory-cgroups.tsv" "4294967296	3000000000	low 0 high 0 max 12 oom 3 oom_kill 1" "collect records max, peak and events"
expect_file_contains "${work_dir}/collected/memory-cgroups.tsv" "canton	otherid	false	0	4294967296	cgroup not found" "collect says plainly when a cgroup is missing"
expect_file_contains "${work_dir}/collected/kernel-oom.log" "Killed process 248 (postgres)" "collect keeps the kernel OOM line"
expect_file_contains "${work_dir}/collected/kernel-log-status.txt" "3 lines scanned, 1 matched" "collect records the kernel log scan"

if [ "${failures}" -ne 0 ]; then
  echo "${failures} assertion(s) failed" >&2
  exit 1
fi
echo "all localnet memory assertions passed"
