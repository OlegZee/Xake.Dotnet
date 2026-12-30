# Session: fsc-solution

`build.fsc.fsx` runs on the published `Xake.Dotnet` 5.3.0 and describes its projects with a `Solution`: the lock and assembly
rules, `lockOf` and `outOf` are gone. First on 5.2.0 (branch `build/fsc-solution`, PR #43), moved to the API of 5.3.0 on
2026-12-31 (branch `build/fsc-solution-5.3` from `dev` at `278c157`).

- `Output` has no `$(project)`: the folder stays `out/Release/<framework>/`, which CI hashes and the locks name.
- `xake.fingerprints` keeps the lines of the descriptions only. That a lock is stale is in the lock (`Evaluation.Imports`), and
  `build` stops there; it used to warn.
- On 5.2.0 the locks gained their inputs, nothing else; the 14 files of `out/Release` were the same bytes as with 5.1.0.
- On 5.3.0 the locks and `xake.fingerprints` need no change (`update-locks` leaves them as they are), and the 14 files of
  `out/Release` are the same bytes as with 5.2.0 (macOS, a full build of each, `.xake.fsc` and `out/Release` deleted before).

## Next step

`tracker.md`.
