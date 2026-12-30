# Session notes

Cross-feature facts and traps of this repository; feature state lives in `docs/features/<name>/`.
The engine's notes are in [Xake's docs/session.md](https://github.com/OlegZee/Xake/blob/dev/docs/session.md).

## Origin

- The code came from Xake with its history, cut by `tools/import-from-xake.py` (a
  `git fast-export`/`fast-import` path filter, deterministic: the same Xake commit gives the same
  SHAs). The first cut (split step S4) was at Xake `af45852` (tag `v4.0.0-preview.1`): 617 Xake
  commits, 155 kept, 134 files. A later cut from Xake `dev` contains those 155 commits unchanged
  and merges on top as a normal merge; the path rules, the subject rewrite (a trailing `(#N)`
  and `Merge pull request #N from` -> `OlegZee/Xake#N`), the mapping of the owner's work
  address to the GitHub noreply address and the neutral names in old file versions (words
  matched by hash, `NAMES`) must not change between cuts. The cut tip itself needs no
  replacement: the filter's tree check fails if it does. No branch is kept for
  the cut: rerun the filter in a scratch clone and merge the fetched ref.
- Import PRs are merged with a merge commit, never squash or rebase.
- The 1.x code of 2018 is on `master` up to the 1.x tip and under `v1.1.0`, `v1.1.4`,
  `legacy-1.x`.

## Release state

- `Xake.Dotnet` 5.3.0 (2026-12-29, `feature/release-5.3.0`, `docs/features/release-5.3.0/`): `Solution` with plain paths and one rule (PR #44), a
  break of the API of 5.2.0. Preview on `dev`: `v5.3.0-preview.1` (`527d1fa`). The consumer's script was moved to it in a draft and
  compared with the one on 5.2.0, on macOS and Windows: the same assemblies, satellites and imported locks.
- `Xake.Dotnet` 5.2.0 (2026-12-26, `feature/release-5.2.0`, `docs/features/release-5.2.0/`): `Solution`, source masks in the locks
  of plain blocks, fixes of the import (PR #29-#41). Previews on `dev`: `v5.2.0-preview.1` (`3cbb409`), `-preview.2` (`4da838d`),
  `-preview.3` (`d08248c`). A consumer's script was moved to `Solution` on them and compared with the old one, on macOS and
  Windows: the compiler's output and the imported locks are the same bytes.
- `Xake.Dotnet` 5.1.0 (2026-12-23, `feature/release-5.1.0`): the F# compiler from a package,
  `docs/features/fsc-toolset/` (PR #26). `Xake.FSharp.Compiler` is published on its own from
  https://github.com/OlegZee/xake-fsharp-compiler-pack. Published through
  Trusted Publishing (PR #28); the tag `v5.1.0` was moved to that commit before anything was on nuget.org.
- `Xake.Dotnet` 5.0.0 (2026-11-21, `feature/scripts-xake5`, `docs/features/scripts-xake5/`): the
  port to Xake 5 (`docs/features/xake5/`, PR #24, published as `5.0.0-preview.1` on
  `[5.0.0-preview.2, 6.0)`), the floor raised to the released engine, `XakeVersion`
  `[5.0.0, 6.0)`, and both build scripts on Xake 5.0.0. PR #25 squash-merged into `dev`, tag
  `v5.0.0` on that merge (`41fa6e8`), on nuget.org the same day.
- `Xake.Dotnet` 4.4.0 (2026-11-19), squash-merged into `dev` one PR at a time: SDK 11 runner
  images (#17, `docs/features/sdk11/`), declared inputs of generated binaries (#16,
  `lock-inputs`), the `deps.json` version from the lock (#18, `deps-version`), Windows paths in
  recorded analyzer configs (#19, `editorconfig-paths`), .NET Framework reference assemblies from
  the package (#20, `netfx-refasm`), the legacy projects recipe and guard (#21,
  `legacy-recipe`), the source order independent of the importing OS (#22, `source-order`).
  Previews `v4.4.0-preview.1` (`b82100b`) and `v4.4.0-preview.2` (`2f89bfd`) were checked by a
  consumer on macOS and a Windows VM: Windows locks equal the macOS ones. Tag `v4.4.0` on the
  release-notes merge; `publish.yml` pushes the package; `master` follows by `--ff-only`.
  `feature/import-file-casing` (#12) is not in it: closed without a merge.
- `Xake.Dotnet` 4.3.0 (satellite assemblies, `docs/features/satellites/`): PR #15 squash-merged
  into `dev`, tag `v4.3.0` on that merge (2026-11-08); `publish.yml` pushes the package;
  `master` follows by `--ff-only`. New package dependency `System.Reflection.Metadata` 8.0.0.
- `Xake.Dotnet` 4.2.0 (the version as a token in a recorded lock,
  `docs/features/lock-version-params/`): PR #13 squash-merged into `dev`, tag `v4.2.0` on that
  merge (`22d61e0`, 2026-11-07); `publish.yml` pushed the package, on nuget.org the same day.
  `master` follows by `--ff-only`.
- `Xake.Dotnet` 4.1.0 (WPF projects recorded, `docs/features/wpf-record/`): PR #9 merged into
  `dev`, tag `v4.1.0` on that merge (2026-11-06); `publish.yml` pushes the package.
- `Xake.Dotnet` 4.0.0 (2026-11-03) on Xake 4.0.0, floor `[4.0.0, 5.0)`: PR #4 merged into `dev`, tag
  `v4.0.0` (`68c786b`).
- Still open from S9 (the owner, on nuget.org): deprecate and unlist `Xake.Hermetic.Dotnet` and the
  1.1.x versions of `Xake.Dotnet`; all are listed and not deprecated (checked 2026-12-23).
- `bump-base` keeps the UTF-8 BOM of `src/dotnet/Xake.Dotnet.fsproj` (it used to drop it).

## Build facts

- The scripts run on Xake 5 (2026-11-21): the root's `.xake` and `.xake.fsc` are database 0.7. A
  checkout switched back to a branch on Xake 4 recreates them (Xake 4 cannot read 0.7; a full
  rebuild, no failure).
- `build.fsx` bootstraps on `Xake 5.0.0`; `build.fsc.fsx` on `Xake 5.0.0` + `Xake.Dotnet 5.3.0`, whose `Solution` it is
  (`docs/features/fsc-solution/`). `testjobs.fsx` has no `#r` of its own (loaded by both). The samples pin `Xake 5.0.0`.
- `bump-base` needs no `LOCK_REFRESH` any more: a version the description names reaches the lock (`Locks.keptVersions`, 5.2.0).
- The self-build stamps no assembly version (0.0.0.0; `-d VERSION` changes nothing): the descriptions have none. The
  package is built by `build.fsx`, which does.
- `src/hermetic` cannot be a project reference of `src/dotnet` (it references `src/dotnet`): the
  `IncludeHermeticOutput` target of `src/dotnet/Xake.Dotnet.fsproj` builds it with an explicit
  `MSBuild` call while packing and adds its dll and xml to `lib/<tfm>/`.
- The `Xake` package carries `Xake.dll` only from `4.0.0-preview.2` (Xake S-D14); earlier ones
  also carried an older `Xake.Dotnet.dll`. The hermetic code uses the pattern module (`PatternAst`,
  `MaskText`, Xake #131), first in `4.0.0-preview.3`; the `XakeVersion` floor is `4.0.0` (release 4.0.0).
- The test rules (`test`, `test-build::<project>`, `test::<project>/<slice>`) are typed
  commands in `testjobs.fsx`, shared by both scripts; a command always runs, so `test` never
  skips a stale `dotnet build` (the old `.xake` trap is gone).
- The test projects share `src/dotnet`: `test-restore` restores them one after another, then
  `test-build::<project>` builds with `--no-restore` (two restores at once raced on
  `src/dotnet/obj/project.assets.json`, seen in CI's `xake-latest`), one build at a time (two at once raced on
  `src/dotnet/obj/`, MSB3030 for `Xake.Dotnet.pdb`, seen there too, 2026-12-25).
- An import refuses the SDK's own copy of `FSharp.Core` in the package folder (`docs/features/fsharp-core-import/`). A
  checkout whose tests ran before that has it in `src/dotnet.tests/~testout~/*/.packages/fsharp.core/`, and tests that
  import F# projects fail there: delete `~testout~`.
- The self-build's locks name the compiler package `Xake.FSharp.Compiler` 10.0.403 (`FSC_TOOLSET` in
  `build.fsc.fsx`), not an SDK: any SDK runs the script, given a .NET 10 runtime, 10.0.14 or newer,
  for fsc itself.
- The hermetic tests that describe "the repository's own projects" (`DescriptionImportTests`,
  `DescribedTests`, `LocksTests`, `BuildFromLockTests`) use `src/dotnet` and `src/hermetic`
  with the engine as the package `Xake`; they need nuget.org (the `Xake` package) to restore.

## Feature folders

- Released in 5.3.0 (2026-12-29): `docs/features/solution-paths/`, `release-5.3.0/`; open: the "Later" items of
  `solution-paths/tracker.md`, the consumer's move from the preview (`release-5.3.0/`).
- `docs/features/fsc-solution/`: `build.fsc.fsx` on `Solution`, of 5.3.0 since 2026-12-31; open: the "Later" item of its `tracker.md`.
- Released in 5.2.0 (2026-12-26): `docs/features/solution-api/`, `solution-layouts/`,
  `lock-masks/`, `mask-escapes/`, `fsharp-core-import/`, `import-prune-data/`, `release-5.2.0/`. What is open is in their
  `tracker.md`, mostly the "Later" items.
- `docs/features/fsc-toolset/`, `release-5.1.0/`, `trusted-publishing/`, `self-build-toolset/`: 5.1.0 and
  after it (2026-12-23). Open: the owner's questions in `fsc-toolset/brief.md`, the old API key on
  nuget.org (`trusted-publishing/`).
- `docs/features/xake5/`, `scripts-xake5/`: released in 5.0.0 (2026-11-21); open: an optional Windows VM
  check (`xake5/`) and the "Later" items, `bump-base` among them.
- Released in 4.4.0 (2026-11-19); what is open is in their `tracker.md` (a consumer's confirmation in
  `deps-version/` and `source-order/`, hermetic tests on Windows in `sdk11/`, the "Later" items):
  `docs/features/sdk11/`, `lock-inputs/` (post-compile outputs through the same declaration),
  `deps-version/`, `editorconfig-paths/`, `netfx-refasm/`, `legacy-recipe/`, `source-order/`
  (test projects on Windows: testhost x64 in `App/Content`).
- Open observation (2026-11-19, a consumer's Windows re-import): a lock whose only difference
  would be the importing SDK's patch version (`"Sdk": "8.0.427"` vs 8.0.428) is not rewritten;
  check whether that is intended and document it.
- `docs/features/satellites/`: released in 4.3.0; open: the consumer check of the redesigned
  API and its `tracker.md` "Later" items (run folders with a referenced lock's satellites, F#
  satellites from a lock).
- `docs/features/lock-version-params/`: released in 4.2.0; open only the "Later" items of its
  `tracker.md` (`FileVersion` as a token, a `Pack` helper for dependency versions).
- `docs/features/hermetic-windows/`: the remaining work of the hermetic-on-Windows findings (moved from
  Xake on 2026-11-03); start with its `session.md`, "Next step".
