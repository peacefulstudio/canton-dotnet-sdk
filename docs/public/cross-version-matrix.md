# Canton cross-version compatibility matrix

The Canton ledger clients are exercised against more than one Canton release. The
`Cross-version matrix` workflow (`.github/workflows/cross-version-matrix.yaml`) boots a
LocalNet per Canton release and runs the live-ledger suites against it. It runs weekly and on
demand (`workflow_dispatch`), on GitHub-hosted `ubuntu-latest` runners, one matrix cell per job.

## Supported Canton versions

The clients target Canton Ledger API v2. `Canton.Ledger.Grpc` downloads the Canton Ledger API proto files from Maven Central during its build.

| SDK Version | Canton Version |
|-----------------|----------------|
| 0.8.0 and later | 3.7.x |
| 0.7.x | 3.6.x |
| 0.6.x | 3.5.x |

Before `0.6.0` the `Canton.Ledger.*` packages had their own version line:

| `Canton.Ledger.*` Version | Canton Version |
|-----------------|----------------|
| 0.4.1 – 0.5.x | 3.5.x |
| 0.4.0 | 3.4.x |
| 0.2.x | 3.4.x |
| 0.1.x | 3.4.x |

The clients support Canton 3.7 only. Running them against a participant older than 3.7 is untested and unsupported. If you're still on 3.6, use 0.7.x. This release's vendored protos and JSON Ledger API spec are pinned at Canton `3.7.7`. Any `3.7.x` patch works for both clients, because the vendored surface is stable within the minor. The clients are exercised on synchronizers at protocol version 37, the protocol version every Canton Network runs.

A weekly cross-version matrix, described below, runs the live-ledger suites against every Canton 3.7 patch that's live on a Canton Network (MainNet, TestNet or DevNet), plus a non-gating LocalNet unreleased (`dev`) cell. It publishes a results table per run.

## Cells

The workflow's `include:` list is the single source of truth for which cells run. There are
two kinds:

- **Live releases.** One gating cell per Canton 3.7 patch running on a Canton Network, each on
  the matching [canton-localnet](https://github.com/peacefulstudio/canton-localnet) release tag.
  A cell is added when a patch goes live on a network, and removed when no network runs it any
  more. The baseline (`<CantonVersion>` in `Directory.Build.props`) is one of these. The cells
  run the synchronizer at protocol version 37, LocalNet's default and the protocol version
  every Canton Network runs.
- **LocalNet unreleased (`dev`).** Runs canton-localnet's unreleased `dev` branch with no
  version expectation, as an early warning for the next LocalNet release. It is non-gating, so
  a red result never fails the run.

Each cell:

1. checks out canton-localnet at its ref, raises its Postgres memory limit from 2g to 4g
   (`.github/scripts/postgres-memory-limit.sh`, failing if the limit cannot be found, and
   leaving a limit that is already 4g or more alone), and brings the stack up with PQS
   enabled, then fails unless the running Postgres container really has that limit;
2. reads the participant's `GET /v2/version` and fails unless it reports the cell's expected
   Canton version, so a cell cannot silently run a different patch than it claims;
3. runs the gRPC integration suite, the PQS round-trip test, the REST (JSON Ledger API)
   conformance suite and the cross-transport parity suite. The REST suites are gated
   fail-closed by `LedgerApiVersionSkewGuard`: they hard-fail unless the participant's Canton
   minor is one the vendored spec accepts, with no environment override.

Adding a cell is one line in `include:`, for example
`- {order: 2, cell: 'Canton 3.7.N', localnet-ref: vX.Y.Z-N, image-tag: '', expected-canton: 3.7.N, gating: true}`.
`order` sets the row order in the results table; an empty `image-tag` keeps the release's own
Splice images.

## Results

- **Job summary.** The run's `Matrix results` job writes a cell table (LocalNet ref, Splice
  images, expected and reported Canton version, gating, result) and a per-suite table
  (succeeded, failed, skipped, total) to its summary.
- **Artifact.** The same job uploads the raw results as the `cross-version-matrix` artifact,
  kept for 90 days.
- **Memory evidence.** Every cell, green or red, uploads a `cross-version-memory-<order>`
  artifact (kept for 90 days). `docker-stats.tsv` and `postgres-processes.tsv` sample every
  container's memory and the number of Postgres server processes while the suites run, waiting
  ten seconds between samples. `memory-cgroups.tsv` records, per container, Docker's OOM flag and restart count,
  and the cgroup's `memory.max`, `memory.peak` and `memory.events` (`oom_kill` above zero means
  the kernel killed a process in that container). `kernel-oom.log` holds the kernel log lines
  about OOM kills and `kernel-log-status.txt` says whether the kernel log was readable.
- **Release notes.** `scripts/cross-version-matrix-table.sh fetch` renders the latest completed
  `main` run's tables as Markdown, with a link to that run; pass `--run <run-id>` to render a
  specific run.

## Synchronizer id formats

Canton 3.4 reports synchronizer ids as `name::fingerprint`; Canton 3.5 appends the protocol
version (`name::fingerprint::35-0`). No 3.4 participant is in the matrix, so compatibility with
both formats is pinned offline instead: the `SynchronizerIdWireFormatTests` classes in
`tests/Canton.Ledger.Kernel.Tests`, `tests/Canton.Ledger.Grpc.Client.Tests` and
`tests/Canton.Ledger.Rest.Client.Tests` feed both formats through every transport seam that
reads or writes a synchronizer id (stream projection, active-contract reads, reassignment
source and target, command and disclosed-contract submission, vetted-package reads) and
assert each id comes through verbatim.

## Codegen: supported Daml-LF input

The codegen reads DARs, not participants, so it has no Canton axis. What it supports is the
set of Daml-LF versions a DAR's packages are compiled at. A version is supported when a
fixture built at it is generated, decoded, and round-tripped live against LocalNet over gRPC and REST in CI. A version that is only generated and decoded is preview input.

| Daml-LF | Proven by | Live on LocalNet |
|---|---|---|
| 2.1 | every fixture (the `daml-prim` / `daml-stdlib` packages are 2.1), and `richtypes` | `richtypes` |
| 2.2 | `nonserializable` | `nonserializable` |
| 2.3 | `defaulttarget` (the compiler's default) and `contractkeys` | `contractkeys` |
| 2.4 | `lf24` | `lf24` |

Daml-LF 2.5-rc1 (`lf25rc1`) is preview input: Standalone mode accepts it, but it is not supported.

The fixtures are built with Daml SDK 3.7. In `Standalone` mode, the default of
`Daml.Codegen.CSharp.MSBuild`, a DAR compiled at any Daml-LF version other than these and 2.5-rc1 is rejected with an
error that names the version. `dpm codegen-cs`, which `Dpm` mode runs, does not check the
version: it decodes any version Daml's `daml-lf-archive` reader accepts, and code generated
from a version outside this table is not covered by this claim.
