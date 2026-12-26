# Tracker: scripts-xake5

One line per item. Status as of 2026-12-23: released in 5.0.0; "Later" is open.

## Release

- [x] The release date in `docs/release-notes.md`: 2026-11-21, also the merge day
- [x] PR #25 `feature/scripts-xake5` squash-merged into `dev` (`41fa6e8`, 2026-11-21)
- [x] CI `build-fsc` confirms the fsc self-build on SDK 10.0.403 (PR #25)
- [x] Tag `v5.0.0` on `41fa6e8`, published 2026-11-21; `master` followed
- [x] After the publish: `build.fsc.fsx` on `#r "nuget: Xake.Dotnet, 5.0.0"` (PR #27, `3289ba4`)

## Later (out of scope, proposals for the owner)

- [x] (Fixed by 5.2.0, `../fsc-solution/`) `bump-base` does not re-resolve Xake in the locks: its `LOCK_REFRESH` environment variable does not reach the lock rule (`Var.read` of the build variable); `update-locks -d LOCK_REFRESH=Xake` does
- [ ] `bump-base`'s `XakeFloor.newest` and its messages still speak of "4.x" (works for 5.x: it takes every major >= 4)

## Done

- [x] `XakeVersion` `[5.0.0, 6.0)` by `bump-base -d XAKE_FLOOR=5.0.0` (BOM kept); description and its test fixture copy follow (2026-11-21)
- [x] Locks on Xake 5.0.0 (`update-locks -d LOCK_REFRESH=Xake -d NUGET_FETCH=on`), the SDK 10.0.403 `Compiler` lines put back, `xake.fingerprints` recomputed (2026-11-21)
- [x] `build.fsx` on `Xake 5.0.0`; `build.fsc.fsx` on `Xake 5.0.0` + `Xake.Dotnet 5.0.0-preview.1`; samples on `Xake 5.0.0` (2026-11-21)
- [x] Getting-started `#r` lines and ranges to 5.0.0: readme, hermetic-guide, tasks, hermetic lock/workflows/versioning, src readmes (2026-11-21)
- [x] Release notes `5.0.0`; `docs/session.md` Release state and Build facts (2026-11-21)
