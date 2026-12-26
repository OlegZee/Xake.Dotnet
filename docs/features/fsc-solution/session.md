# Session: fsc-solution

Branch `build/fsc-solution` from `dev` at `0844444` (5.2.0). `build.fsc.fsx` runs on the published `Xake.Dotnet` 5.2.0 and describes
its projects with a `Solution`: the lock and assembly rules, `lockOf` and `outOf` are gone.

- `Outputs` has no `(project:*)`: the folder stays `out/Release/<framework>/`, which CI hashes and the locks name.
- `xake.fingerprints` keeps the lines of the descriptions only. That a lock is stale is in the lock (`Evaluation.Imports`), and
  `build` stops there; it used to warn.
- The locks gained their inputs, nothing else. The 14 files of `out/Release` are the same bytes as with 5.1.0, from the old locks and the new.

## Next step

`tracker.md`.
