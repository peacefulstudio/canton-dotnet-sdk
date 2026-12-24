#!/usr/bin/env bash
# Copyright 2026 Peaceful Studio OÜ
# SPDX-License-Identifier: Apache-2.0

set -uo pipefail

usage() {
  cat <<EOF
Usage: $0

Regression test for check.sh. Builds throwaway releases and a throwaway Splice repository
served over file:// and asserts the Action, in release-tarball mode (no oracle-jar):

  1. passes when the manifest lists each fixture at the published layout, <tier>/<name>.json;
  2. compares against the JSON the manifest names, not a hardcoded <tier>/<name>.json, so a
     manifest that relocates its fixtures still passes;
  3. never reads an unlisted <tier>/<name>.json lying next to a relocated, listed fixture;
  4. fails naming the DAR and the tier when the manifest has no entry for a DAR;
  5. fails naming the DAR, the tier and the file when the manifest lists a file the tarball lacks.

And with a Splice commit and an oracle-jar (java is stubbed):

  6. hands the producer each Splice DAR byte for byte as the pinned commit's git tree holds it;
  7. fails naming the DAR and the commit when the remote serves other bytes for that DAR.

Needs buf, jq, git and a sha256sum on PATH.
EOF
}

case "${1:-}" in
  -h | --help)
    usage
    exit 0
    ;;
esac

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
checker="${script_dir}/check.sh"
repo_root="$(cd "${script_dir}/../.." && pwd)"
version=9.9.9
dar_type=daml.codegen.intermediate.IntermediateDar

tmp_root="$(mktemp -d)"
trap 'rm -rf "${tmp_root}"' EXIT

failures=0

corpus_dar_names() {
  find "${repo_root}/conformance" -name '*.dar' | LC_ALL=C sort | while IFS= read -r dar; do
    basename "$dar" .dar
  done
}

corpus_dar_path() {
  find "${repo_root}/conformance" -name "$1.dar" | head -n 1
}

sha_of() {
  sha256sum "$1" | awk '{print $1}'
}

convert() {
  (cd "${repo_root}/proto" && buf convert intermediate_dar.proto --type "$dar_type" --from "$1" --to "$2")
}

stub_binpb="${tmp_root}/stub.binpb"
stub_json="${tmp_root}/stub.json"
decoy_json="${tmp_root}/decoy.json"
printf '{"main":{"packageName":"Stub"}}' >"${tmp_root}/stub.raw.json"
printf '{"main":{"packageName":"Decoy"}}' >"${tmp_root}/decoy.raw.json"
convert "${tmp_root}/stub.raw.json#format=json" "${stub_binpb}#format=binpb"
convert "${stub_binpb}#format=binpb" "${tmp_root}/stub.canon.json#format=json"
jq -S . "${tmp_root}/stub.canon.json" >"${stub_json}"
convert "${tmp_root}/decoy.raw.json#format=json" "${tmp_root}/decoy.binpb#format=binpb"
convert "${tmp_root}/decoy.binpb#format=binpb" "${tmp_root}/decoy.canon.json#format=json"
jq -S . "${tmp_root}/decoy.canon.json" >"${decoy_json}"

place_fixture() {
  local root=$1 directory=$2 stem=$3
  mkdir -p "${root}/${directory}"
  cp "${stub_binpb}" "${root}/${directory}/${stem}.binpb"
  cp "${stub_json}" "${root}/${directory}/${stem}.json"
}

tier_entry() {
  local root=$1 directory=$2 stem=$3
  jq -n \
    --arg binpb "${directory}/${stem}.binpb" \
    --arg binpbSha256 "$(sha_of "${root}/${directory}/${stem}.binpb")" \
    --arg json "${directory}/${stem}.json" \
    --arg jsonSha256 "$(sha_of "${root}/${directory}/${stem}.json")" \
    '{binpb: $binpb, binpbSha256: $binpbSha256, json: $json, jsonSha256: $jsonSha256}'
}

build_release() {
  local scenario=$1 serving="${tmp_root}/${1}-serving" content="${tmp_root}/${1}-content" entries="${tmp_root}/${1}-entries.jsonl"
  local name full_dir=full shape_dir=shape stem full_entry
  mkdir -p "${serving}/v${version}" "${content}"
  : >"$entries"
  [ "$scenario" = published ] || { full_dir=layout-full; shape_dir=layout-shape; }
  while IFS= read -r name; do
    stem=$name
    [ "$scenario" = published ] || stem="${name}.expected"
    place_fixture "$content" "$full_dir" "$stem"
    place_fixture "$content" "$shape_dir" "$stem"
    if [ "$scenario" = decoy ]; then
      mkdir -p "${content}/full"
      cp "$decoy_json" "${content}/full/${name}.json"
    fi
    [ "$scenario" = missing-entry ] && [ "$name" = richtypes ] && continue
    full_entry=$(tier_entry "$content" "$full_dir" "$stem")
    if [ "$scenario" = missing-file ] && [ "$name" = richtypes ]; then
      rm "${content}/${full_dir}/${stem}.json"
    fi
    jq -n \
      --arg name "$name" \
      --arg darSha256 "$(sha_of "$(corpus_dar_path "$name")")" \
      --argjson full "$full_entry" \
      --argjson shape "$(tier_entry "$content" "$shape_dir" "$stem")" \
      '{name: $name, source: {darSha256: $darSha256}, full: $full, shape: $shape}' >>"$entries"
  done < <(corpus_dar_names)
  jq -n --slurpfile fixtures "$entries" '{version: "9.9.9", fixtures: $fixtures}' >"${content}/manifest.json"
  tar -czf "${serving}/v${version}/intermediate-fixtures-${version}.tar.gz" -C "$content" .
  cp "${repo_root}/proto/intermediate_dar.proto" "${serving}/v${version}/intermediate_dar-${version}.proto"
  (cd "${serving}/v${version}" && sha256sum "intermediate-fixtures-${version}.tar.gz" "intermediate_dar-${version}.proto" >SHA256SUMS)
  printf '%s' "$serving"
}

run_check() {
  local serving=$1 output_file=$2
  RELEASE_BASE_URL="file://${serving}" \
    INPUT_VERSION="$version" \
    INPUT_TIER=full \
    INPUT_PRODUCER='cp "$STUB_BINPB" "$OUT"' \
    STUB_BINPB="$stub_binpb" \
    GITHUB_OUTPUT="${output_file}.out" \
    GITHUB_STEP_SUMMARY="${output_file}.summary" \
    "$checker" >"$output_file" 2>&1
}

expect() {
  local expected="$1" description="$2" scenario="$3" needle="${4:-}" output status=0 serving
  serving=$(build_release "$scenario")
  run_check "$serving" "${tmp_root}/${scenario}.log" || status=$?
  output=$(cat "${tmp_root}/${scenario}.log")
  if [ "$status" -ne "$expected" ]; then
    echo "FAIL: ${description}: expected exit ${expected}, got ${status}: ${output}"
    failures=$((failures + 1))
    return
  fi
  if [ -n "$needle" ] && [[ "$output" != *"$needle"* ]]; then
    echo "FAIL: ${description}: output lacks '${needle}': ${output}"
    failures=$((failures + 1))
    return
  fi
  echo "ok: ${description}"
}

expect 0 "published layout passes" published
expect 0 "a relocated manifest layout passes" relocated
expect 0 "an unlisted fixture beside a relocated one is ignored" decoy
expect 1 "a DAR missing from the manifest is named with its tier" missing-entry "richtypes (tier full)"
expect 1 "a listed file missing from the tarball is named with its DAR and tier" missing-file "richtypes (tier full)"

splice_dar=splice-amulet-1.0.0.dar
splice_dar_bytes='the bytes the pinned commit holds'

build_splice_remote() {
  local remote="${tmp_root}/${1}-splice"
  git init --quiet "$remote"
  git -C "$remote" config uploadpack.allowFilter true
  mkdir -p "${remote}/daml/dars"
  printf '%s' "$splice_dar_bytes" >"${remote}/daml/dars/${splice_dar}"
  git -C "$remote" add "daml/dars/${splice_dar}"
  git -C "$remote" -c user.name=test -c user.email=test@example.invalid -c commit.gpgsign=false \
    commit --quiet -m "splice dars"
  printf '%s' "$remote"
}

serve_other_bytes_for_the_dar() {
  local remote=$1 forger="${tmp_root}/forger" committed forged
  committed=$(git -C "$remote" rev-parse "HEAD:daml/dars/${splice_dar}")
  git init --quiet "$forger"
  forged=$(printf 'bytes the pinned commit never held' | git -C "$forger" hash-object -w --stdin)
  cp -f "${forger}/.git/objects/${forged:0:2}/${forged:2}" "${remote}/.git/objects/${committed:0:2}/${committed:2}"
}

stub_java_dir="${tmp_root}/stub-java"
mkdir -p "$stub_java_dir"
cat >"${stub_java_dir}/java" <<'STUB'
#!/usr/bin/env bash
while [ "$#" -gt 0 ]; do
  [ "$1" = --out ] && cp "$STUB_BINPB" "$2"
  shift
done
STUB
chmod +x "${stub_java_dir}/java"
: >"${tmp_root}/oracle.jar"

run_splice_check() {
  local remote=$1 output_file=$2
  PATH="${stub_java_dir}:${PATH}" \
    SPLICE_GIT_URL="file://${remote}" \
    INPUT_SPLICE="$(git -C "$remote" rev-parse HEAD)" \
    INPUT_ORACLE_JAR="${tmp_root}/oracle.jar" \
    INPUT_TIER=full \
    INPUT_PRODUCER='case "$DAR" in */splice-dars/*) [ "$(cat "$DAR")" = "$SPLICE_DAR_BYTES" ] || exit 1 ;; esac; cp "$STUB_BINPB" "$OUT"' \
    SPLICE_DAR_BYTES="$splice_dar_bytes" \
    STUB_BINPB="$stub_binpb" \
    GITHUB_OUTPUT="${output_file}.out" \
    GITHUB_STEP_SUMMARY="${output_file}.summary" \
    "$checker" >"$output_file" 2>&1
}

expect_splice() {
  local expected="$1" description="$2" scenario="$3" needle="$4" output status=0 remote
  remote=$(build_splice_remote "$scenario")
  [ "$scenario" = splice-forged ] && serve_other_bytes_for_the_dar "$remote"
  run_splice_check "$remote" "${tmp_root}/${scenario}.log" || status=$?
  output=$(cat "${tmp_root}/${scenario}.log")
  needle=${needle//COMMIT/$(git -C "$remote" rev-parse HEAD)}
  if [ "$status" -ne "$expected" ]; then
    echo "FAIL: ${description}: expected exit ${expected}, got ${status}: ${output}"
    failures=$((failures + 1))
    return
  fi
  if [[ "$output" != *"$needle"* ]]; then
    echo "FAIL: ${description}: output lacks '${needle}': ${output}"
    failures=$((failures + 1))
    return
  fi
  echo "ok: ${description}"
}

expect_splice 0 "a Splice DAR reaches the producer as the pinned commit holds it" splice-faithful \
  "PASS splice-amulet-1.0.0 (tier full)"
expect_splice 1 "a Splice DAR the remote serves with other bytes is named with its commit" splice-forged \
  "cannot fetch splice-amulet-1.0.0.dar as the blob splice commit COMMIT holds"

if [ "$failures" -ne 0 ]; then
  echo "${failures} failure(s)"
  exit 1
fi
