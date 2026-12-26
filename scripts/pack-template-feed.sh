#!/usr/bin/env bash
# Copyright 2026 Peaceful Studio OÜ
# SPDX-License-Identifier: Apache-2.0

set -euo pipefail

usage() {
  cat <<EOF
Usage: $0 <feed-directory> <artifacts-directory> [<package-id>...]

Packs published packages of this repository into <feed-directory> the way the
dotnet new canton-app template tests consume them: one Release dotnet pack per
package, building under <artifacts-directory>, which also receives the codegen
tools the umbrella package bundles (<artifacts-directory>/tools/), so a pack
never rewrites the in-tree src/Daml.Codegen.CSharp.MSBuild/tools/. With no
<package-id>, packs every id in scripts/published-package-ids.txt, in order.
Relative directories are resolved against the caller's working directory; both
are created. Stops at the first failed pack.

The template tests' PackedTemplateFixture packs through this script, and reads
an earlier run's feed instead when CANTON_PROJECT_TEMPLATES_PACKED_FEED names it.

Exit codes: 0 every package packed, 1 a pack failed, 2 bad usage.
EOF
}

case "${1:-}" in
  -h | --help)
    usage
    exit 0
    ;;
esac

if [ "$#" -lt 2 ]; then
  usage >&2
  exit 2
fi

absolute_directory() {
  mkdir -p "$1"
  (cd "$1" && pwd)
}

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
feed="$(absolute_directory "$1")"
artifacts="$(absolute_directory "$2")"
shift 2

package_ids=("$@")
if [ "${#package_ids[@]}" -eq 0 ]; then
  while IFS= read -r line || [ -n "${line}" ]; do
    package_id="$(tr -d '[:space:]' <<<"${line}")"
    [ -n "${package_id}" ] && package_ids+=("${package_id}")
  done <"${root}/scripts/published-package-ids.txt"
fi

cd "${root}"
for package_id in "${package_ids[@]}"; do
  if ! dotnet pack "${root}/src/${package_id}/${package_id}.csproj" -c Release \
    --artifacts-path "${artifacts}" -p:ToolPublishDir="${artifacts}/tools/" -o "${feed}"; then
    echo "::error::dotnet pack of ${package_id} failed, so the template feed in ${feed} is incomplete." >&2
    exit 1
  fi
done
