# Tracker: solution-api

- [x] Design (`brief.md`), prototype over the API of 5.1.0; the owner's decisions
- [x] A declared version reaches the lock (`Locks.keptVersions`): PR #35
- [x] `Locks.generate` writes `Evaluation.Imports`; `Locks.compile` checks every lock that has them
- [x] `Solution` (`src/hermetic/Solution.fs`), `Import.recordWith` (no description), `Locks.compileFrom`
- [x] Tests: `SolutionTests.fs`
- [x] `hermetic/lock.md`, release notes
- [ ] Owner: review, squash-merge (after PR #35)
- [ ] The guide (PR #34): sections 2 and 3 become one script
- [ ] After a release: `build.fsc.fsx` on `Solution` (it runs on the published package)
- [ ] A consumer's script on a preview

## Later

- [ ] One restore for many descriptions in `Solution.lock` (`Locks.restoreAll`)
- [ ] WPF, versions and extra roots tried with a solution; Windows
- [ ] Mark `needAll`, `runFolder`, the `...With` twins and `compileAs` obsolete after a release with `Solution`
