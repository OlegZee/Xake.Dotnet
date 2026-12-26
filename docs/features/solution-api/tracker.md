# Tracker: solution-api

- [x] Design (`brief.md`), prototype over the API of 5.1.0; the owner's decisions
- [x] A declared version reaches the lock (`Locks.keptVersions`): PR #35
- [x] `Locks.generate` writes `Evaluation.Imports`; `Locks.compile` checks every lock that has them
- [x] `Solution` (`src/hermetic/Solution.fs`), `Import.recordWith` (no description), `Locks.compileFrom`
- [x] Tests: `SolutionTests.fs`
- [x] `hermetic/lock.md`, release notes
- [x] PR #36 squash-merged into `dev` (`a773a48`)
- [x] The guide: sections 2 and 3 are one script
- [ ] After a release: `build.fsc.fsx` on `Solution` (it runs on the published package)
- [x] A consumer's script on a preview (`../solution-layouts/`)

## Later

- [ ] One restore for many descriptions in `Solution.lock` (`Locks.restoreAll`)
- [x] WPF, versions and extra roots tried with a solution; Windows (a consumer's script, 5.2.0-preview.3)
- [ ] Mark `needAll`, `runFolder`, the `...With` twins and `compileAs` obsolete after a release with `Solution`
