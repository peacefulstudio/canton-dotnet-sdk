#!/usr/bin/env bash
# Copyright 2026 Peaceful Studio OÜ
# SPDX-License-Identifier: Apache-2.0

set -uo pipefail

usage() {
  cat <<EOF
Usage: $0

Regression test for scripts/pack-template-feed.sh. Copies the script into
throwaway trees with a stub dotnet that records each call, and asserts it:

  1. packs every id of scripts/published-package-ids.txt, in order, skipping
     blank lines and trimming spaces and carriage returns, from the tree root;
  2. packs only the package ids named after the two directories;
  3. resolves relative feed and artifacts directories against the caller's
     working directory and creates them;
  4. stops at the first failed pack and names the package;
  5. fails with exit 2 when a directory argument is missing;
  6. publishes the bundled codegen tools under <artifacts-directory>/tools/
     instead of the in-tree tools directory.
EOF
}

case "${1:-}" in
  -h | --help)
    usage
    exit 0
    ;;
esac

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
packer="${script_dir}/pack-template-feed.sh"

tmp_root="$(mktemp -d)"
trap 'rm -rf "${tmp_root}"' EXIT

stub_bin="${tmp_root}/bin"
mkdir -p "${stub_bin}"
cat >"${stub_bin}/dotnet" <<'STUB'
#!/usr/bin/env bash
printf '%s|%s\n' "${PWD}" "$*" >>"${STUB_DOTNET_LOG}"
[ "$2" != "${STUB_DOTNET_FAIL_ON:-}" ]
STUB
chmod +x "${stub_bin}/dotnet"

failures=0

pass() { echo "  ok: $1"; }
fail() {
  echo "  FAIL: $1" >&2
  failures=$((failures + 1))
}

new_tree() {
  local tree="${tmp_root}/$1"
  mkdir -p "${tree}/scripts"
  cp "${packer}" "${tree}/scripts/pack-template-feed.sh"
  printf 'Daml.Runtime\n\n  Canton.Ledger.Grpc.Client \r\nCanton.ProjectTemplates\r\n' >"${tree}/scripts/published-package-ids.txt"
  (cd "${tree}" && pwd)
}

run_packer() {
  local tree="$1" log="$2"
  shift 2
  PATH="${stub_bin}:${PATH}" STUB_DOTNET_LOG="${log}" "${tree}/scripts/pack-template-feed.sh" "$@"
}

echo "pack-template-feed.sh packs every published package by default"
tree="$(new_tree default)"
log="${tmp_root}/default.log"
: >"${log}"
if run_packer "${tree}" "${log}" "${tree}/feed" "${tree}/artifacts" >/dev/null 2>&1; then
  expected="${tree}|pack ${tree}/src/Daml.Runtime/Daml.Runtime.csproj -c Release --artifacts-path ${tree}/artifacts -p:ToolPublishDir=${tree}/artifacts/tools/ -o ${tree}/feed
${tree}|pack ${tree}/src/Canton.Ledger.Grpc.Client/Canton.Ledger.Grpc.Client.csproj -c Release --artifacts-path ${tree}/artifacts -p:ToolPublishDir=${tree}/artifacts/tools/ -o ${tree}/feed
${tree}|pack ${tree}/src/Canton.ProjectTemplates/Canton.ProjectTemplates.csproj -c Release --artifacts-path ${tree}/artifacts -p:ToolPublishDir=${tree}/artifacts/tools/ -o ${tree}/feed"
  if [ "$(cat "${log}")" = "${expected}" ]; then
    pass "one Release pack per manifest id, in order, from the tree root"
  else
    fail "unexpected dotnet calls:
$(cat "${log}")"
  fi
else
  fail "exited non-zero on a tree whose packs all succeed"
fi

echo "pack-template-feed.sh packs only the ids it is given"
tree="$(new_tree named)"
log="${tmp_root}/named.log"
: >"${log}"
if run_packer "${tree}" "${log}" "${tree}/feed" "${tree}/artifacts" Canton.ProjectTemplates >/dev/null 2>&1; then
  expected="${tree}|pack ${tree}/src/Canton.ProjectTemplates/Canton.ProjectTemplates.csproj -c Release --artifacts-path ${tree}/artifacts -p:ToolPublishDir=${tree}/artifacts/tools/ -o ${tree}/feed"
  if [ "$(cat "${log}")" = "${expected}" ]; then
    pass "packs the one named id"
  else
    fail "unexpected dotnet calls:
$(cat "${log}")"
  fi
else
  fail "exited non-zero packing one named id"
fi

echo "pack-template-feed.sh resolves relative directories against the caller's working directory"
tree="$(new_tree relative)"
caller="${tmp_root}/caller"
mkdir -p "${caller}"
caller="$(cd "${caller}" && pwd)"
log="${tmp_root}/relative.log"
: >"${log}"
if (cd "${caller}" && run_packer "${tree}" "${log}" out/feed out/artifacts Daml.Runtime >/dev/null 2>&1); then
  expected="${tree}|pack ${tree}/src/Daml.Runtime/Daml.Runtime.csproj -c Release --artifacts-path ${caller}/out/artifacts -p:ToolPublishDir=${caller}/out/artifacts/tools/ -o ${caller}/out/feed"
  if [ "$(cat "${log}")" = "${expected}" ] && [ -d "${caller}/out/feed" ] && [ -d "${caller}/out/artifacts" ]; then
    pass "absolute paths under the caller's directory, both created"
  else
    fail "unexpected dotnet calls or missing directories:
$(cat "${log}")"
  fi
else
  fail "exited non-zero with relative directories"
fi

echo "pack-template-feed.sh stops at the first failed pack and names it"
tree="$(new_tree failing)"
log="${tmp_root}/failing.log"
: >"${log}"
output="$(STUB_DOTNET_FAIL_ON="${tree}/src/Canton.Ledger.Grpc.Client/Canton.Ledger.Grpc.Client.csproj" \
  run_packer "${tree}" "${log}" "${tree}/feed" "${tree}/artifacts" 2>&1)"
status=$?
if [ "${status}" -ne 0 ] \
  && grep -q 'Canton.Ledger.Grpc.Client' <<<"${output}" \
  && [ "$(wc -l <"${log}" | tr -d ' ')" = 2 ]; then
  pass "exit ${status}, names Canton.Ledger.Grpc.Client, packs nothing after it"
else
  fail "status ${status}, output: ${output}, calls:
$(cat "${log}")"
fi

echo "pack-template-feed.sh refuses a missing directory argument"
tree="$(new_tree usage)"
log="${tmp_root}/usage.log"
: >"${log}"
run_packer "${tree}" "${log}" "${tree}/feed" >/dev/null 2>&1
status=$?
if [ "${status}" -eq 2 ] && [ ! -s "${log}" ]; then
  pass "exit 2 and no pack"
else
  fail "status ${status}, calls:
$(cat "${log}")"
fi

if [ "${failures}" -ne 0 ]; then
  echo "${failures} check(s) failed" >&2
  exit 1
fi
echo "all checks passed"
